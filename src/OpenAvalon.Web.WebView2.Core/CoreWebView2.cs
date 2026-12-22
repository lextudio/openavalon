using System.Text.Json;
using LeXtudio.Web.WebView2.Core.Backends;

namespace Microsoft.Web.WebView2.Core;

/// <summary>A page in a web view: navigation, scripts and messages between the page and the host.</summary>
public class CoreWebView2 : IWebViewBackendClient
{
    private IWebViewBackend? _backend;

    internal CoreWebView2(CoreWebView2Environment environment)
    {
        Environment = environment;
        Settings = new CoreWebView2Settings(() => _backend?.ApplySettings(Settings!));
    }

    internal Action<bool>? FocusChanged { get; set; }

    internal Func<CoreWebView2MoveFocusReason, bool>? MoveFocusRequested { get; set; }

    /// <summary>The environment that created this web view.</summary>
    public CoreWebView2Environment Environment { get; }

    /// <summary>What the page may do and which of the engine's own features are on.</summary>
    public CoreWebView2Settings Settings { get; }

    /// <summary>The address of the current document.</summary>
    public string Source => Backend.Source;

    /// <summary>The title of the current document.</summary>
    public string DocumentTitle => Backend.DocumentTitle;

    /// <summary>Whether <see cref="GoBack"/> has somewhere to go.</summary>
    public bool CanGoBack => Backend.CanGoBack;

    /// <summary>Whether <see cref="GoForward"/> has somewhere to go.</summary>
    public bool CanGoForward => Backend.CanGoForward;

    /// <summary>A navigation is about to start; a handler may cancel it.</summary>
    public event EventHandler<CoreWebView2NavigationStartingEventArgs>? NavigationStarting;

    /// <summary><see cref="Source"/> changed.</summary>
    public event EventHandler<CoreWebView2SourceChangedEventArgs>? SourceChanged;

    /// <summary>A new document started to load.</summary>
    public event EventHandler<CoreWebView2ContentLoadingEventArgs>? ContentLoading;

    /// <summary>A navigation finished, loaded or failed.</summary>
    public event EventHandler<CoreWebView2NavigationCompletedEventArgs>? NavigationCompleted;

    /// <summary><see cref="CanGoBack"/> or <see cref="CanGoForward"/> may have changed.</summary>
    public event EventHandler<object>? HistoryChanged;

    /// <summary><see cref="DocumentTitle"/> changed.</summary>
    public event EventHandler<object>? DocumentTitleChanged;

    /// <summary>The page called <c>window.chrome.webview.postMessage</c>.</summary>
    public event EventHandler<CoreWebView2WebMessageReceivedEventArgs>? WebMessageReceived;

    /// <summary>
    /// A script calls <c>alert</c>, <c>confirm</c> or <c>prompt</c> while
    /// <see cref="CoreWebView2Settings.AreDefaultScriptDialogsEnabled"/> is false: the host shows its own dialog, or
    /// none. The script waits until the handlers return.
    /// </summary>
    public event EventHandler<CoreWebView2ScriptDialogOpeningEventArgs>? ScriptDialogOpening;

    /// <summary>
    /// The page wants an address in a new window (a link with a target, <c>window.open</c>). Left unhandled, the
    /// backend decides: WebKit backends open an http or https link the user clicked in the system's browser.
    /// </summary>
    public event EventHandler<CoreWebView2NewWindowRequestedEventArgs>? NewWindowRequested;

    private IWebViewBackend Backend => _backend ?? throw new InvalidOperationException("The web view is closed.");

    internal void Attach(IWebViewBackend backend)
    {
        _backend = backend;
        backend.ApplySettings(Settings);
    }

    internal void Detach() => _backend = null;

    /// <summary>Starts loading an address.</summary>
    /// <exception cref="ArgumentException">The address is not an absolute URI.</exception>
    public void Navigate(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!Uri.TryCreate(uri, UriKind.Absolute, out _))
        {
            throw new ArgumentException("The address must be an absolute URI.", nameof(uri));
        }

        Backend.Navigate(uri);
    }

    /// <summary>Starts loading an address with an HTTP method, headers and a body (a form post).</summary>
    /// <exception cref="ArgumentException">The address is not an absolute URI.</exception>
    public void NavigateWithWebResourceRequest(CoreWebView2WebResourceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Uri.TryCreate(request.Uri, UriKind.Absolute, out _))
        {
            throw new ArgumentException("The address must be an absolute URI.", nameof(request));
        }

        byte[]? body = null;
        if (request.Content is { } content)
        {
            using var copy = new MemoryStream();
            content.CopyTo(copy);
            body = copy.ToArray();
        }

        Backend.Navigate(request.Uri, request.Method, request.Headers.ToArray(), body);
    }

    /// <summary>Shows a document given as HTML text.</summary>
    public void NavigateToString(string htmlContent)
    {
        ArgumentNullException.ThrowIfNull(htmlContent);
        Backend.NavigateToString(htmlContent);
    }

    /// <summary>Loads the current document again.</summary>
    public void Reload() => Backend.Reload();

    /// <summary>Stops the navigation in progress.</summary>
    public void Stop() => Backend.Stop();

    /// <summary>Goes to the earlier history entry.</summary>
    public void GoBack() => Backend.GoBack();

    /// <summary>Goes to the later history entry.</summary>
    public void GoForward() => Backend.GoForward();

    /// <summary>
    /// Runs a script in the top document. The task's result is the script's value as JSON text; a value JSON cannot
    /// hold, and no value, are <c>null</c>.
    /// </summary>
    public Task<string> ExecuteScriptAsync(string javaScript)
    {
        ArgumentNullException.ThrowIfNull(javaScript);
        return Backend.ExecuteScriptAsync(javaScript);
    }

    /// <summary>
    /// Adds a script that runs in every new document before the page's own scripts. The task's result is the id that
    /// <see cref="RemoveScriptToExecuteOnDocumentCreated"/> takes.
    /// </summary>
    public Task<string> AddScriptToExecuteOnDocumentCreatedAsync(string javaScript)
    {
        ArgumentNullException.ThrowIfNull(javaScript);
        return Backend.AddDocumentCreatedScriptAsync(javaScript);
    }

    /// <summary>Removes a script that <see cref="AddScriptToExecuteOnDocumentCreatedAsync"/> added.</summary>
    public void RemoveScriptToExecuteOnDocumentCreated(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        Backend.RemoveDocumentCreatedScript(id);
    }

    /// <summary>
    /// Sends the page a message whose value is the given JSON: listeners of the <c>message</c> event of
    /// <c>window.chrome.webview</c> get it as <c>event.data</c>.
    /// </summary>
    /// <exception cref="ArgumentException">The text is not JSON.</exception>
    public void PostWebMessageAsJson(string webMessageAsJson)
    {
        ArgumentNullException.ThrowIfNull(webMessageAsJson);
        ThrowIfMessagesDisabled();
        try
        {
            using (JsonDocument.Parse(webMessageAsJson))
            {
            }
        }
        catch (JsonException e)
        {
            throw new ArgumentException("The message is not JSON.", nameof(webMessageAsJson), e);
        }

        Backend.PostWebMessage(webMessageAsJson);
    }

    /// <summary>Sends the page a message whose value is a string.</summary>
    public void PostWebMessageAsString(string webMessageAsString)
    {
        ArgumentNullException.ThrowIfNull(webMessageAsString);
        ThrowIfMessagesDisabled();
        Backend.PostWebMessage(JsonSerializer.Serialize(webMessageAsString));
    }

    private void ThrowIfMessagesDisabled()
    {
        if (!Settings.IsWebMessageEnabled)
        {
            throw new InvalidOperationException("Web messages are turned off (CoreWebView2Settings.IsWebMessageEnabled).");
        }
    }

    bool IWebViewBackendClient.NavigationStarting(ulong navigationId, string uri, bool isUserInitiated, bool isRedirected)
    {
        var args = new CoreWebView2NavigationStartingEventArgs(navigationId, uri, isUserInitiated, isRedirected);
        NavigationStarting?.Invoke(this, args);
        return args.Cancel;
    }

    void IWebViewBackendClient.SourceChanged(bool isNewDocument) =>
        SourceChanged?.Invoke(this, new CoreWebView2SourceChangedEventArgs(isNewDocument));

    void IWebViewBackendClient.ContentLoading(ulong navigationId, bool isErrorPage) =>
        ContentLoading?.Invoke(this, new CoreWebView2ContentLoadingEventArgs(navigationId, isErrorPage));

    void IWebViewBackendClient.NavigationCompleted(
        ulong navigationId, bool isSuccess, int httpStatusCode, CoreWebView2WebErrorStatus webErrorStatus) =>
        NavigationCompleted?.Invoke(
            this, new CoreWebView2NavigationCompletedEventArgs(navigationId, isSuccess, httpStatusCode, webErrorStatus));

    void IWebViewBackendClient.HistoryChanged() => HistoryChanged?.Invoke(this, EventArgs.Empty);

    void IWebViewBackendClient.DocumentTitleChanged() => DocumentTitleChanged?.Invoke(this, EventArgs.Empty);

    void IWebViewBackendClient.WebMessageReceived(string source, string json)
    {
        // A page cannot reach the host while messages are off.
        if (Settings.IsWebMessageEnabled)
        {
            WebMessageReceived?.Invoke(this, new CoreWebView2WebMessageReceivedEventArgs(source, json));
        }
    }

    internal string ExecuteScriptAndWait(string javaScript)
    {
        Task<string> result = ExecuteScriptAsync(javaScript);
        Backend.RunEventsUntil(result);
        return result.GetAwaiter().GetResult();
    }

    void IWebViewBackendClient.FocusChanged(bool focused) => FocusChanged?.Invoke(focused);

    bool IWebViewBackendClient.MoveFocusRequested(CoreWebView2MoveFocusReason reason) => MoveFocusRequested?.Invoke(reason) ?? false;

    string? IWebViewBackendClient.ScriptDialogOpening(string uri, CoreWebView2ScriptDialogKind kind, string message, string defaultText)
    {
        var args = new CoreWebView2ScriptDialogOpeningEventArgs(uri, kind, message, defaultText);
        ScriptDialogOpening?.Invoke(this, args);
        return args.IsAccepted ? (kind == CoreWebView2ScriptDialogKind.Prompt ? args.ResultText ?? string.Empty : string.Empty) : null;
    }

    bool IWebViewBackendClient.NewWindowRequested(string uri, bool isUserInitiated)
    {
        var args = new CoreWebView2NewWindowRequestedEventArgs(uri, isUserInitiated);
        NewWindowRequested?.Invoke(this, args);
        return args.Handled;
    }
}
