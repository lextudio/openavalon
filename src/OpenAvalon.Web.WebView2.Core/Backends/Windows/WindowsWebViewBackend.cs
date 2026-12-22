using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Web.WebView2.Core;
using static OpenAvalon.Web.WebView2.Core.Backends.Windows.Com;

namespace OpenAvalon.Web.WebView2.Core.Backends.Windows;

/// <summary>Creates web views on the WebView2 runtime, the system's web view of Windows.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsWebViewBackendFactory : IWebViewBackendFactory
{
    public string BrowserVersionString => GetBrowserVersionString(null);

    public string GetBrowserVersionString(string? browserExecutableFolder) =>
        WebView2Runtime.GetVersion(WebView2Runtime.Find(browserExecutableFolder, out _));

    public async Task<IWebViewBackend> CreateAsync(WebViewBackendRequest request, IWebViewBackendClient client)
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
        {
            throw new InvalidOperationException("A web view is created on the thread of the user interface, which is single-threaded (STAThread).");
        }

        if (!WindowsWebViewBackend.IsWindow(request.ParentView))
        {
            throw new ArgumentException("The parent view is not a window.", nameof(request));
        }

        WebView2Environment environment = await WebView2Environment.AcquireAsync(
            request.BrowserExecutableFolder, request.UserDataFolder, request.Options?.AdditionalBrowserArguments, request.Options?.Language);
        var backend = new WindowsWebViewBackend(environment, request.ParentView, client);
        try
        {
            backend.Start(await backend.CreateControllerAsync());
            return backend;
        }
        catch
        {
            backend.Dispose();
            throw;
        }
    }
}

/// <summary>One web view of the WebView2 runtime, in a window of its own inside the host's window.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class WindowsWebViewBackend : IWebViewBackend
{
    private static readonly ConcurrentDictionary<nint, WindowsWebViewBackend> s_backends = new(); // by their container
    private static ushort s_containerClass;

    private readonly IWebViewBackendClient _client;
    private readonly HashSet<TaskCompletionSource<string>> _answers = []; // the calls the engine has not answered

    // The engine's view lies in a container, a child window that covers what is seen of it (SetClip).
    private nint _container, _parent, _moveHook;
    private readonly WebView2Environment _shared;
    private nint _environment; // of _shared
    private nint _controller, _webView, _settings, _settings2;
    private Action<Exception>? _closing; // ends what waits for the engine
    private Rectangle _bounds, _placedSeen;
    private Rectangle? _clip;
    private Rect _placedView;
    private string? _userAgent; // the engine's own
    private int _handlers; // handlers of the engine's events that have not returned: until then it answers nothing
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private readonly Queue<Action> _reports = new();

    internal WindowsWebViewBackend(WebView2Environment environment, nint parent, IWebViewBackendClient client)
    {
        _shared = environment;
        _environment = environment.Instance;
        _parent = parent;
        _client = client;
        _container = CreateWindowEx(0, GetContainerClass(), 0, WsChild | WsVisible | WsClipChildren | WsClipSiblings, 0, 0, 0, 0, parent, 0, GetModuleHandle(null), 0);
        if (_container == 0)
        {
            int error = Marshal.GetLastPInvokeError();
            _shared.Release();
            throw new System.ComponentModel.Win32Exception(error);
        }

        s_backends[_container] = this;
        // The engine must hear when the window moves, for the places of its menus; a child window is not told.
        _moveHook = SetWinEventHook(EventObjectLocationChange, EventObjectLocationChange, 0, &OnWindowMoved, GetCurrentProcessId(), GetCurrentThreadId(), 0);
    }

    /// <summary>Takes the controller of <see cref="CreateControllerAsync"/>.</summary>
    internal void Start(nint controller)
    {
        if (_container == 0)
        {
            TryCall(controller, Slot.ControllerClose);
            Release(ref controller);
            throw new InvalidOperationException("The window was closed before its web view was there.");
        }

        _controller = controller;
        Connect();
        Layout();
    }

    internal Task<nint> CreateControllerAsync()
    {
        var created = new TaskCompletionSource<nint>(TaskCreationOptions.RunContinuationsAsynchronously);
        nint handler = ComCallback.Create(Iid.ControllerCompleted, (hr, controller) =>
        {
            WebView2Runtime.Complete(created, (int)hr, controller);
            return Ok;
        });
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Method(_environment, Slot.EnvironmentCreateController))(_environment, _container, handler));
        }
        finally
        {
            Release(ref handler);
        }

        return created.Task;
    }

    private void Connect()
    {
        nint webView = GetObject(_controller, Slot.ControllerGetWebView);
        _webView = Query(webView, Iid.WebView2);
        Release(ref webView);
        if (_webView == 0)
        {
            throw new PlatformNotSupportedException("The WebView2 runtime of this system is too old.");
        }

        _settings = GetObject(_webView, Slot.GetSettings);
        _settings2 = Query(_settings, Iid.Settings2);
        if (_settings2 != 0)
        {
            _userAgent = GetString(_settings2, Slot.GetUserAgent);
        }

        On(_webView, Slot.AddNavigationStarting, Iid.NavigationStarting, OnNavigationStarting);
        On(_webView, Slot.AddSourceChanged, Iid.SourceChanged, args =>
        {
            bool isNewDocument = GetBool(args, Slot.SourceChangedGetIsNewDocument);
            Report(() => _client.SourceChanged(isNewDocument));
        });
        On(_webView, Slot.AddContentLoading, Iid.ContentLoading, args =>
        {
            (ulong id, bool isErrorPage) = (GetULong(args, Slot.LoadingGetId), GetBool(args, Slot.LoadingGetIsErrorPage));
            Report(() => _client.ContentLoading(id, isErrorPage));
        });
        On(_webView, Slot.AddHistoryChanged, Iid.HistoryChanged, _ => Report(_client.HistoryChanged));
        On(_webView, Slot.AddNavigationCompleted, Iid.NavigationCompleted, OnNavigationCompleted);
        On(_webView, Slot.AddDocumentTitleChanged, Iid.DocumentTitleChanged, _ => Report(_client.DocumentTitleChanged));
        On(_webView, Slot.AddWebMessageReceived, Iid.WebMessageReceived, args =>
        {
            (string source, string json) = (GetString(args, Slot.MessageGetSource), GetString(args, Slot.MessageGetJson));
            Report(() => _client.WebMessageReceived(source, json));
        });
        On(_webView, Slot.AddScriptDialogOpening, Iid.ScriptDialogOpening, OnScriptDialogOpening);
        ConnectFeatures();
        On(_controller, Slot.ControllerAddGotFocus, Iid.FocusChanged, _ => _client.FocusChanged(true));
        On(_controller, Slot.ControllerAddLostFocus, Iid.FocusChanged, _ => _client.FocusChanged(false));
        On(_controller, Slot.ControllerAddMoveFocusRequested, Iid.MoveFocusRequested, args =>
        {
            if (_client.MoveFocusRequested((CoreWebView2MoveFocusReason)GetInt(args, Slot.MoveFocusGetReason)))
            {
                Put(args, Slot.MoveFocusPutHandled, true);
            }
        });
    }

    private void On(nint source, int slot, in Guid iid, Action<nint> handler)
    {
        bool isAnswered = iid == Iid.NavigationStarting || iid == Iid.ScriptDialogOpening || iid == Iid.NewWindowRequested ||
            iid == Iid.PermissionRequested || iid == Iid.DownloadStarting || iid == Iid.WebResourceRequested;
        AddHandler(source, slot, iid, (_, args) =>
        {
            _handlers++;
            try
            {
                if (isAnswered)
                {
                    Deliver(); // what came before the event that the engine waits for
                }

                handler(args);
            }
            finally
            {
                _handlers--;
            }

            return Ok;
        });
    }

    // The engine answers nothing while a handler runs, so a host that asks the page something and waits (WebBrowser.InvokeScript
    // when the document is complete) would wait for ever. Events that the engine needs no answer to are raised after its call
    // has returned, in their order.
    private void Report(Action report)
    {
        _reports.Enqueue(report);
        if (_context == null)
        {
            Deliver();
        }
        else
        {
            _context.Post(static state => ((WindowsWebViewBackend)state!).Deliver(), this);
        }
    }

    private void Deliver()
    {
        while (_container != 0 && _reports.TryDequeue(out Action? report))
        {
            report();
        }
    }

    private void OnNavigationStarting(nint args)
    {
        if (_client.NavigationStarting(GetULong(args, Slot.StartingGetId), GetString(args, Slot.StartingGetUri),
            GetBool(args, Slot.StartingGetIsUserInitiated), GetBool(args, Slot.StartingGetIsRedirected)))
        {
            Put(args, Slot.StartingPutCancel, true);
        }
    }

    private void OnNavigationCompleted(nint args)
    {
        int status = 0;
        nint args2 = Query(args, Iid.NavigationCompletedArgs2);
        if (args2 != 0)
        {
            try
            {
                status = GetInt(args2, Slot.Completed2GetHttpStatus);
            }
            finally
            {
                Release(ref args2);
            }
        }

        (ulong id, bool isSuccess, int error) =
            (GetULong(args, Slot.CompletedGetId), GetBool(args, Slot.CompletedGetIsSuccess), GetInt(args, Slot.CompletedGetError));
        Report(() => _client.NavigationCompleted(id, isSuccess, status, (CoreWebView2WebErrorStatus)error));
    }

    private void OnScriptDialogOpening(nint args)
    {
        var kind = (CoreWebView2ScriptDialogKind)GetInt(args, Slot.DialogGetKind);
        string? answer = _client.ScriptDialogOpening(
            GetString(args, Slot.DialogGetUri), kind, GetString(args, Slot.DialogGetMessage), GetString(args, Slot.DialogGetDefaultText));
        if (answer != null)
        {
            if (kind == CoreWebView2ScriptDialogKind.Prompt)
            {
                Put(args, Slot.DialogPutResultText, answer);
            }

            Call(args, Slot.DialogAccept);
        }
    }

    public string Source => GetString(WebView, Slot.GetSource);

    public string DocumentTitle => GetString(WebView, Slot.GetDocumentTitle);

    public bool CanGoBack => GetBool(WebView, Slot.GetCanGoBack);

    public bool CanGoForward => GetBool(WebView, Slot.GetCanGoForward);

    private nint WebView => _webView != 0 ? _webView : throw new InvalidOperationException("The web view is closed: its window is gone.");

    public void Navigate(string uri) => Put(WebView, Slot.Navigate, uri);

    public void Navigate(string uri, string method, IReadOnlyList<KeyValuePair<string, string>> headers, byte[]? body)
    {
        nint webView = WebView, environment = Query(_environment, Iid.Environment2), stream = 0, request = 0;
        if (environment == 0)
        {
            throw new PlatformNotSupportedException("The WebView2 runtime of this system is too old.");
        }

        try
        {
            if (body != null)
            {
                stream = CreateStream(body);
            }

            var lines = new StringBuilder();
            foreach ((string name, string value) in headers)
            {
                lines.Append(name).Append(": ").Append(value).Append("\r\n");
            }

            fixed (char* address = uri, verb = method, header = lines.ToString())
            {
                Check(((delegate* unmanaged[Stdcall]<nint, char*, char*, nint, char*, nint*, int>)Method(environment, Slot.Environment2CreateRequest))(
                    environment, address, verb, stream, header, &request));
            }

            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(webView, Slot.NavigateWithRequest))(webView, request));
        }
        finally
        {
            Release(ref request);
            Release(ref stream);
            Release(ref environment);
        }
    }

    public void NavigateToString(string html) => Put(WebView, Slot.NavigateToString, html);

    public void Reload() => Call(WebView, Slot.Reload);

    public void Stop() => Call(WebView, Slot.Stop);

    public void GoBack() => Call(WebView, Slot.GoBack);

    public void GoForward() => Call(WebView, Slot.GoForward);

    public Task<string> ExecuteScriptAsync(string script) => Ask(Slot.ExecuteScript, script, Iid.ExecuteScriptCompleted);

    public Task<string> AddDocumentCreatedScriptAsync(string script) => Ask(Slot.AddDocumentCreatedScript, script, Iid.AddScriptCompleted);

    private Task<string> Ask(int slot, string text, in Guid iid)
    {
        nint webView = WebView;
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _answers.Add(answer);
        try
        {
            CallWithHandler(webView, slot, text, iid, (hr, result) =>
            {
                _answers.Remove(answer);
                if ((int)hr < 0)
                {
                    answer.TrySetException(Marshal.GetExceptionForHR((int)hr, -1)!);
                }
                else
                {
                    answer.TrySetResult(Marshal.PtrToStringUni(result) ?? "null");
                }

                return Ok;
            });
        }
        catch
        {
            _answers.Remove(answer);
            throw;
        }

        return answer.Task;
    }

    public void RemoveDocumentCreatedScript(string id) => Put(WebView, Slot.RemoveDocumentCreatedScript, id);

    public void PostWebMessage(string json) => Put(WebView, Slot.PostWebMessageAsJson, json);

    public void ApplySettings(CoreWebView2Settings settings)
    {
        _ = WebView;
        Put(_settings, Slot.PutIsScriptEnabled, settings.IsScriptEnabled);
        Put(_settings, Slot.PutIsWebMessageEnabled, settings.IsWebMessageEnabled);
        Put(_settings, Slot.PutAreDefaultScriptDialogsEnabled, settings.AreDefaultScriptDialogsEnabled);
        Put(_settings, Slot.PutAreDevToolsEnabled, settings.AreDevToolsEnabled);
        Put(_settings, Slot.PutAreDefaultContextMenusEnabled, settings.AreDefaultContextMenusEnabled);
        Put(_settings, Slot.PutIsZoomControlEnabled, settings.IsZoomControlEnabled);
        Put(_settings, Slot.PutAreHostObjectsAllowed, settings.AreHostObjectsAllowed);
        if (_settings2 != 0)
        {
            string agent = settings.UserAgent.Length == 0 ? _userAgent! : settings.UserAgent;
            if (GetString(_settings2, Slot.GetUserAgent) != agent)
            {
                Put(_settings2, Slot.PutUserAgent, agent);
            }
        }
    }

    // A host places its web view whenever its layout changes, also after the window that held it is gone: that is no error.

    public void SetBounds(Rectangle bounds)
    {
        _bounds = bounds;
        Layout();
    }

    public void SetClip(Rectangle? clip)
    {
        _clip = clip;
        Layout();
    }

    // The container covers what is seen of the web view; the web view keeps its whole size inside it.
    private void Layout()
    {
        if (_controller == 0)
        {
            return;
        }

        Rectangle seen = _clip is { } clip ? Rectangle.Intersect(clip, _bounds) : _bounds;
        if (seen.Width <= 0 || seen.Height <= 0)
        {
            seen = new Rectangle(_bounds.Location, Size.Empty);
        }

        if (seen != _placedSeen)
        {
            _placedSeen = seen;
            SetWindowPos(_container, 0, seen.X, seen.Y, seen.Width, seen.Height, SwpNoActivate); // above its siblings
        }

        int left = _bounds.X - seen.X, top = _bounds.Y - seen.Y;
        var view = new Rect(left, top, left + _bounds.Width, top + _bounds.Height);
        if (view != _placedView)
        {
            _placedView = view;
            CheckPlacement(((delegate* unmanaged[Stdcall]<nint, Rect, int>)Method(_controller, Slot.ControllerPutBounds))(_controller, view));
        }
    }

    public void SetVisible(bool visible)
    {
        if (_controller != 0)
        {
            ShowWindow(_container, visible ? SwShowNoActivate : SwHide);
            CheckPlacement(((delegate* unmanaged[Stdcall]<nint, int, int>)Method(_controller, Slot.ControllerPutIsVisible))(_controller, visible ? 1 : 0));
        }
    }

    public void SetZoomFactor(double zoomFactor)
    {
        _ = WebView;
        Check(((delegate* unmanaged[Stdcall]<nint, double, int>)Method(_controller, Slot.ControllerPutZoomFactor))(_controller, zoomFactor));
    }

    public Size GetParentSize() => GetClientRect(_parent, out Rect client) ? new Size(client.Right, client.Bottom) : Size.Empty;

    public void SetParent(nint parentView)
    {
        if (_controller == 0 || parentView == _parent)
        {
            return;
        }

        if (SetWindowParent(_container, parentView) == 0)
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
        }

        _parent = parentView;
        CheckPlacement(TryCall(_controller, Slot.ControllerNotifyParentMoved));
    }

    public void RunEventsUntil(Task task)
    {
        // The engine calls nothing while one of its events is being handled: the task would never end.
        if (_handlers != 0 && !task.IsCompleted)
        {
            throw new InvalidOperationException(
                "The web view is raising an event and answers when its handler has returned. Call the page later.");
        }

        while (!task.IsCompleted)
        {
            // The answers come through the messages of this thread.
            MsgWaitForMultipleObjectsEx(0, null, 50, QsAllInput, MwmoInputAvailable);
            while (!task.IsCompleted && PeekMessage(out Message message, 0, 0, 0, PmRemove))
            {
                if (message.Id == WmQuit)
                {
                    PostQuitMessage((int)message.WParam); // for the loop of the application
                    throw new InvalidOperationException("The application ends.");
                }

                TranslateMessage(message);
                DispatchMessage(message);
            }
        }
    }

    public void MoveFocus(CoreWebView2MoveFocusReason reason)
    {
        _ = WebView;
        CheckPlacement(((delegate* unmanaged[Stdcall]<nint, int, int>)Method(_controller, Slot.ControllerMoveFocus))(_controller, (int)reason));
    }

    public void ReleaseFocus()
    {
        nint focus = GetFocus();
        if (_container != 0 && focus != 0 && (focus == _container || IsChild(_container, focus)))
        {
            SetFocus(_parent);
        }
    }

    public void Dispose()
    {
        nint container = _container;
        Close();
        if (container != 0)
        {
            DestroyWindow(container);
        }
    }

    // Also when the host's window goes, and the container with it.
    private void Close()
    {
        nint container = _container;
        _container = 0;
        if (container != 0)
        {
            s_backends.TryRemove(container, out _);
        }

        if (_moveHook != 0)
        {
            UnhookWinEvent(_moveHook);
            _moveHook = 0;
        }

        // Before the engine ends them with an error of its own.
        TaskCompletionSource<string>[] answers = [.. _answers];
        _answers.Clear();
        _reports.Clear();
        foreach (TaskCompletionSource<string> answer in answers)
        {
            answer.TrySetException(new InvalidOperationException("The web view was closed before it answered."));
        }

        _closing?.Invoke(new InvalidOperationException("The web view was closed before it answered."));
        foreach (Download download in _downloads)
        {
            download.Close();
        }

        _downloads.Clear();

        Release(ref _settings2);
        Release(ref _settings);
        Release(ref _webView);
        nint controller = _controller;
        _controller = 0;
        if (controller != 0)
        {
            TryCall(controller, Slot.ControllerClose);
            Release(ref controller);
        }

        _environment = 0;
        _shared.Release();
    }

    private static nint GetContainerClass()
    {
        if (s_containerClass == 0)
        {
            fixed (char* name = "OpenAvalonWebView2Container")
            {
                var windowClass = new WindowClass
                {
                    Size = (uint)sizeof(WindowClass),
                    Procedure = &OnContainerMessage,
                    Instance = GetModuleHandle(null),
                    ClassName = name,
                };
                s_containerClass = RegisterClassEx(windowClass);
            }

            if (s_containerClass == 0)
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
            }
        }

        return s_containerClass;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint OnContainerMessage(nint window, uint message, nint wParam, nint lParam)
    {
        try
        {
            if (message == WmEraseBackground)
            {
                return 1; // the engine's view covers it
            }

            if (message is WmDestroy or WmSetFocus && s_backends.TryGetValue(window, out WindowsWebViewBackend? backend))
            {
                if (message == WmDestroy)
                {
                    backend.Close();
                }
                else if (backend._controller != 0)
                {
                    backend.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
                }
            }
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine(e); // cannot pass through the system
        }

        return DefWindowProc(window, message, wParam, lParam);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnWindowMoved(nint hook, uint eventId, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (objectId != 0 || window == 0)
        {
            return; // the caret and the mouse pointer move too
        }

        foreach (WindowsWebViewBackend backend in s_backends.Values)
        {
            if (backend._moveHook == hook)
            {
                if (backend._controller != 0 && GetAncestor(backend._container, GaRoot) == window)
                {
                    TryCall(backend._controller, Slot.ControllerNotifyParentMoved);
                }

                return;
            }
        }
    }
}
