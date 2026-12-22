using OpenAvalon.Web.WebView2.Core.Backends;

namespace Microsoft.Web.WebView2.Core;

/// <summary>Options for <see cref="CoreWebView2Environment.CreateAsync"/>.</summary>
public class CoreWebView2EnvironmentOptions
{
    /// <summary>Creates the options.</summary>
    public CoreWebView2EnvironmentOptions(string? additionalBrowserArguments = null, string? language = null)
    {
        AdditionalBrowserArguments = additionalBrowserArguments;
        Language = language;
    }

    /// <summary>Command-line switches for a Chromium engine; other engines ignore them.</summary>
    public string? AdditionalBrowserArguments { get; set; }

    /// <summary>The language of the engine's own user interface and of the <c>Accept-Language</c> header.</summary>
    public string? Language { get; set; }
}

/// <summary>The engine and its user data: creates the controllers of web views.</summary>
public class CoreWebView2Environment
{
    private readonly IWebViewBackendFactory _factory;
    private readonly CoreWebView2EnvironmentOptions? _options;
    private readonly string? _browserExecutableFolder;

    private CoreWebView2Environment(
        IWebViewBackendFactory factory, string? browserExecutableFolder, string? userDataFolder, CoreWebView2EnvironmentOptions? options)
    {
        _factory = factory;
        _browserExecutableFolder = string.IsNullOrEmpty(browserExecutableFolder) ? null : browserExecutableFolder;
        BrowserVersionString = factory.GetBrowserVersionString(_browserExecutableFolder); // throws where the engine is missing
        UserDataFolder = userDataFolder ?? string.Empty;
        _options = options;
    }

    /// <summary>The engine and its version.</summary>
    public string BrowserVersionString { get; }

    /// <summary>Where the engine keeps cookies and storage; empty for its default.</summary>
    public string UserDataFolder { get; }

    /// <summary>Creates an environment on the platform's web view engine.</summary>
    /// <param name="browserExecutableFolder">A fixed-version WebView2 runtime (Windows only); other engines ignore it.</param>
    /// <param name="userDataFolder">Where the engine keeps cookies and storage; null for its default.</param>
    /// <param name="options">More options; null for the defaults.</param>
    /// <exception cref="PlatformNotSupportedException">No web view backend is available in this process.</exception>
    public static Task<CoreWebView2Environment> CreateAsync(
        string? browserExecutableFolder = null, string? userDataFolder = null, CoreWebView2EnvironmentOptions? options = null)
    {
        IWebViewBackendFactory factory = WebViewBackends.Current ?? throw new PlatformNotSupportedException(
            "No web view backend is registered for this platform (WebViewBackends.Register).");
        return Task.FromResult(new CoreWebView2Environment(factory, browserExecutableFolder, userDataFolder, options));
    }

    /// <summary>The version of the engine this process would use.</summary>
    /// <exception cref="PlatformNotSupportedException">No web view backend is available in this process.</exception>
    public static string GetAvailableBrowserVersionString(string? browserExecutableFolder = null) =>
        (WebViewBackends.Current ?? throw new PlatformNotSupportedException(
            "No web view backend is registered for this platform (WebViewBackends.Register).")).GetBrowserVersionString(browserExecutableFolder);

    /// <summary>Makes a request for <see cref="CoreWebView2.NavigateWithWebResourceRequest"/>.</summary>
    /// <param name="uri">The address.</param>
    /// <param name="method">The HTTP method.</param>
    /// <param name="postData">The body; null for none.</param>
    /// <param name="headers">The headers, one a line as <c>Name: value</c>; null or empty for none.</param>
    public CoreWebView2WebResourceRequest CreateWebResourceRequest(string uri, string method, Stream? postData, string? headers)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentException.ThrowIfNullOrEmpty(method);
        return new CoreWebView2WebResourceRequest(uri, method, postData, headers);
    }

    /// <summary>Makes a response for <see cref="CoreWebView2WebResourceRequestedEventArgs.Response"/>.</summary>
    /// <param name="content">The body; null for none.</param>
    /// <param name="statusCode">The HTTP status.</param>
    /// <param name="reasonPhrase">The text of the status.</param>
    /// <param name="headers">The headers, one a line as <c>Name: value</c>; null or empty for none.</param>
    public CoreWebView2WebResourceResponse CreateWebResourceResponse(Stream? content, int statusCode, string reasonPhrase, string? headers)
    {
        ArgumentNullException.ThrowIfNull(reasonPhrase);
        return new CoreWebView2WebResourceResponse(content, statusCode, reasonPhrase, headers);
    }

    /// <summary>Creates a web view inside a native parent view (an HWND on Windows, an NSView on macOS, ...).</summary>
    public async Task<CoreWebView2Controller> CreateCoreWebView2ControllerAsync(IntPtr parentWindow)
    {
        if (parentWindow == IntPtr.Zero)
        {
            throw new ArgumentException("A parent view is required.", nameof(parentWindow));
        }

        var webView = new CoreWebView2(this);
        IWebViewBackend backend = await _factory
            .CreateAsync(new WebViewBackendRequest(parentWindow, UserDataFolder.Length == 0 ? null : UserDataFolder, _options, _browserExecutableFolder), webView)
            .ConfigureAwait(true);
        webView.Attach(backend);
        return new CoreWebView2Controller(webView, backend, parentWindow);
    }
}
