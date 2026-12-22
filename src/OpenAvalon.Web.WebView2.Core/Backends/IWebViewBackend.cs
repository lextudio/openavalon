using System.Drawing;
using Microsoft.Web.WebView2.Core;

namespace OpenAvalon.Web.WebView2.Core.Backends;

/// <summary>
/// One platform web view (the WebView2 runtime, WKWebView, Android's WebView, WebKit on Linux) behind
/// <see cref="CoreWebView2"/>. A backend is used on the thread that created it.
/// </summary>
public interface IWebViewBackend : IDisposable
{
    /// <summary>The address of the current document, or <c>about:blank</c>.</summary>
    string Source { get; }

    /// <summary>The title of the current document.</summary>
    string DocumentTitle { get; }

    /// <summary>Whether the history has an earlier entry.</summary>
    bool CanGoBack { get; }

    /// <summary>Whether the history has a later entry.</summary>
    bool CanGoForward { get; }

    /// <summary>Starts loading an absolute address.</summary>
    void Navigate(string uri);

    /// <summary>Starts loading an address with an HTTP method, headers and a body.</summary>
    void Navigate(string uri, string method, IReadOnlyList<KeyValuePair<string, string>> headers, byte[]? body);

    /// <summary>Shows a document given as HTML text.</summary>
    void NavigateToString(string html);

    /// <summary>Loads the current document again.</summary>
    void Reload();

    /// <summary>Stops the navigation in progress.</summary>
    void Stop();

    /// <summary>Goes to the earlier history entry.</summary>
    void GoBack();

    /// <summary>Goes to the later history entry.</summary>
    void GoForward();

    /// <summary>Runs a script in the top document and returns its result as JSON (<c>null</c> for no value).</summary>
    Task<string> ExecuteScriptAsync(string script);

    /// <summary>
    /// <see cref="ExecuteScriptAsync"/>, returning when the script has run. A platform whose thread can run its events
    /// needs no more than <see cref="RunEventsUntil"/>.
    /// </summary>
    string ExecuteScript(string script)
    {
        Task<string> result = ExecuteScriptAsync(script);
        RunEventsUntil(result);
        return result.GetAwaiter().GetResult();
    }

    /// <summary>Adds a script that runs in every new document before the page's own scripts; returns its id.</summary>
    Task<string> AddDocumentCreatedScriptAsync(string script);

    /// <summary>Removes a script that <see cref="AddDocumentCreatedScriptAsync"/> added.</summary>
    void RemoveDocumentCreatedScript(string id);

    /// <summary>
    /// Delivers a message to the page: listeners of <c>window.chrome.webview</c>'s <c>message</c> event get the value
    /// this JSON text stands for.
    /// </summary>
    void PostWebMessage(string json);

    /// <summary>Applies the settings; called once after creation and again whenever one changes.</summary>
    void ApplySettings(CoreWebView2Settings settings);

    /// <summary>Places the web view inside its parent view, in the parent's coordinates.</summary>
    void SetBounds(Rectangle bounds);

    /// <summary>Shows or hides the web view.</summary>
    void SetVisible(bool visible);

    /// <summary>Sets the zoom of the page, 1 for 100%.</summary>
    void SetZoomFactor(double zoomFactor);

    /// <summary>The size of the parent view in the units of the bounds.</summary>
    Size GetParentSize();

    /// <summary>Moves the web view into another native parent view; its bounds count in the new parent.</summary>
    void SetParent(nint parentView);

    /// <summary>
    /// Runs the events of the platform on this thread until the task has ended, for a host that cannot return before
    /// the web view has answered.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A script of the page waits for the host (a script dialog): the page answers nothing until the host returns.
    /// </exception>
    void RunEventsUntil(Task task);

    /// <summary>Gives the web view the keyboard focus.</summary>
    void MoveFocus(CoreWebView2MoveFocusReason reason);

    /// <summary>
    /// Limits the web view to a part of its parent, in the coordinates of the bounds: outside it the view is not drawn and
    /// takes no input. Null for none.
    /// </summary>
    void SetClip(Rectangle? clip);

    /// <summary>Gives the keyboard focus back to the parent view when the web view has it.</summary>
    void ReleaseFocus();

    // What a backend may lack.

    /// <summary>The cookies.</summary>
    IWebViewCookies Cookies => throw Lacks("cookies");

    /// <summary>Reports the requests for the addresses of a pattern (<see cref="IWebViewBackendClient.WebResourceRequested"/>).</summary>
    void AddRequestFilter(string uri, CoreWebView2WebResourceContext context) => throw Lacks("the requests of the page");

    /// <summary>Takes back a filter.</summary>
    void RemoveRequestFilter(string uri, CoreWebView2WebResourceContext context) => throw Lacks("the requests of the page");

    /// <summary>Gives the scripts of the pages an object.</summary>
    [System.Diagnostics.CodeAnalysis.RequiresUnreferencedCode("The members of the object are found by reflection.")]
    void AddHostObject(string name, object value) => throw Lacks("objects of the host");

    /// <summary>Takes back an object.</summary>
    void RemoveHostObject(string name) => throw Lacks("objects of the host");

    private static PlatformNotSupportedException Lacks(string what) =>
        new("OpenAvalon's web view has no support for " + what + " on this system.");
}

/// <summary>What a backend reports back; <see cref="CoreWebView2"/> turns it into the WebView2 events.</summary>
public interface IWebViewBackendClient
{
    /// <summary>A navigation is about to start.</summary>
    /// <returns>True when a handler cancelled it: the backend must not load the address.</returns>
    bool NavigationStarting(ulong navigationId, string uri, bool isUserInitiated, bool isRedirected);

    /// <summary>The address changed; <paramref name="isNewDocument"/> is false for a move inside one document.</summary>
    void SourceChanged(bool isNewDocument);

    /// <summary>The new document started to load.</summary>
    void ContentLoading(ulong navigationId, bool isErrorPage);

    /// <summary>The navigation finished, loaded or failed.</summary>
    void NavigationCompleted(ulong navigationId, bool isSuccess, int httpStatusCode, CoreWebView2WebErrorStatus webErrorStatus);

    /// <summary>The history changed (see <see cref="IWebViewBackend.CanGoBack"/>).</summary>
    void HistoryChanged();

    /// <summary>The document's title changed.</summary>
    void DocumentTitleChanged();

    /// <summary>The page called <c>window.chrome.webview.postMessage</c>; the value arrives as JSON text.</summary>
    void WebMessageReceived(string source, string json);

    /// <summary>The web view got or lost the keyboard focus.</summary>
    void FocusChanged(bool focused);

    /// <summary>The user moved the keyboard focus out of the page.</summary>
    /// <returns>True when the host has moved it; otherwise the backend keeps it in the web view.</returns>
    bool MoveFocusRequested(CoreWebView2MoveFocusReason reason);

    /// <summary>
    /// A script asks for a dialog while the engine's own dialogs are off
    /// (<see cref="CoreWebView2Settings.AreDefaultScriptDialogsEnabled"/>).
    /// </summary>
    /// <returns>The text to answer with when the host accepted the dialog (empty for alert and confirm), else null.</returns>
    string? ScriptDialogOpening(string uri, CoreWebView2ScriptDialogKind kind, string message, string defaultText);

    /// <summary>The page wants an address in a new window.</summary>
    /// <returns>True when the host deals with it; false leaves it to the backend.</returns>
    bool NewWindowRequested(string uri, bool isUserInitiated);

    // What a backend may not report. The handlers may answer later (WebViewDeferrableEventArgs.WhenCompleted).

    /// <summary>The same, from a backend that can show the page in another web view.</summary>
    void NewWindowRequested(CoreWebView2NewWindowRequestedEventArgs args)
    {
    }

    /// <summary>A script closes the window.</summary>
    void WindowCloseRequested()
    {
    }

    /// <summary>A process of the engine ended or hangs.</summary>
    void ProcessFailed(CoreWebView2ProcessFailedKind kind)
    {
    }

    /// <summary>The page asks to be allowed something.</summary>
    void PermissionRequested(CoreWebView2PermissionRequestedEventArgs args)
    {
    }

    /// <summary>A download starts.</summary>
    void DownloadStarting(CoreWebView2DownloadStartingEventArgs args)
    {
    }

    /// <summary>The page loads something that a filter lets through.</summary>
    void WebResourceRequested(CoreWebView2WebResourceRequestedEventArgs args)
    {
    }

    /// <summary>The zoom of the page changed, by the user or the host.</summary>
    void ZoomFactorChanged(double zoomFactor)
    {
    }
}

/// <summary>What a backend is created with.</summary>
/// <param name="ParentView">The native view to put the web view in (an HWND, an NSView, a UIView, an Android View...).</param>
/// <param name="UserDataFolder">Where the engine keeps cookies and storage; null for its default.</param>
/// <param name="Options">The environment's options; null for the defaults.</param>
/// <param name="BrowserExecutableFolder">A fixed version of the WebView2 runtime (Windows only); null for the one of the system.</param>
public sealed record WebViewBackendRequest(
    nint ParentView, string? UserDataFolder, CoreWebView2EnvironmentOptions? Options, string? BrowserExecutableFolder = null);

/// <summary>Creates the platform's web views.</summary>
public interface IWebViewBackendFactory
{
    /// <summary>What <see cref="CoreWebView2Environment.BrowserVersionString"/> returns, such as <c>WebKit 619.1</c>.</summary>
    string BrowserVersionString { get; }

    /// <summary>The version of the engine in a folder; an engine that has no such folders gives its own.</summary>
    /// <param name="browserExecutableFolder">A fixed version of the WebView2 runtime (Windows only); null for the one of the system.</param>
    string GetBrowserVersionString(string? browserExecutableFolder) => BrowserVersionString;

    /// <summary>Creates a web view inside a native parent view.</summary>
    Task<IWebViewBackend> CreateAsync(WebViewBackendRequest request, IWebViewBackendClient client);
}

/// <summary>The backend that <see cref="CoreWebView2Environment"/> uses in this process.</summary>
public static class WebViewBackends
{
    private static IWebViewBackendFactory? s_factory;
    private static IWebViewBackendFactory? s_platform;

    /// <summary>
    /// The registered factory, else the platform's own (WKWebView on macOS and iOS, the WebView2 runtime on Windows; the Android head registers its own), or null
    /// where no backend is available.
    /// </summary>
    public static IWebViewBackendFactory? Current => Volatile.Read(ref s_factory) ?? Platform;

    /// <summary>The backend of a web view, or null when it is closed; for a backend that connects two web views (<see cref="CoreWebView2NewWindowRequestedEventArgs.NewWindow"/>).</summary>
    public static IWebViewBackend? GetBackend(CoreWebView2 webView) => webView.AttachedBackend;

    private static IWebViewBackendFactory? Platform
    {
        get
        {
            if (s_platform == null && (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()))
            {
                s_platform = new Apple.AppleWebViewBackendFactory();
            }
            else if (s_platform == null && OperatingSystem.IsWindows())
            {
                s_platform = new Windows.WindowsWebViewBackendFactory();
            }

            return s_platform;
        }
    }

    /// <summary>
    /// Registers the factory of this process: a host's own backend, or a test's. Returns what was registered before.
    /// </summary>
    public static IWebViewBackendFactory? Register(IWebViewBackendFactory? factory) => Interlocked.Exchange(ref s_factory, factory);
}
