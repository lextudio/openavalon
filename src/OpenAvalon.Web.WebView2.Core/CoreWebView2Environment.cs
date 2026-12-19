using LeXtudio.Web.WebView2.Core.Backends;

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

    private CoreWebView2Environment(IWebViewBackendFactory factory, string? userDataFolder, CoreWebView2EnvironmentOptions? options)
    {
        _factory = factory;
        UserDataFolder = userDataFolder ?? string.Empty;
        _options = options;
    }

    /// <summary>The engine and its version.</summary>
    public string BrowserVersionString => _factory.BrowserVersionString;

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
        return Task.FromResult(new CoreWebView2Environment(factory, userDataFolder, options));
    }

    /// <summary>The version of the engine this process would use.</summary>
    /// <exception cref="PlatformNotSupportedException">No web view backend is available in this process.</exception>
    public static string GetAvailableBrowserVersionString(string? browserExecutableFolder = null) =>
        (WebViewBackends.Current ?? throw new PlatformNotSupportedException(
            "No web view backend is registered for this platform (WebViewBackends.Register).")).BrowserVersionString;

    /// <summary>Creates a web view inside a native parent view (an HWND on Windows, an NSView on macOS, ...).</summary>
    public async Task<CoreWebView2Controller> CreateCoreWebView2ControllerAsync(IntPtr parentWindow)
    {
        if (parentWindow == IntPtr.Zero)
        {
            throw new ArgumentException("A parent view is required.", nameof(parentWindow));
        }

        var webView = new CoreWebView2(this);
        IWebViewBackend backend = await _factory
            .CreateAsync(new WebViewBackendRequest(parentWindow, UserDataFolder.Length == 0 ? null : UserDataFolder, _options), webView)
            .ConfigureAwait(true);
        webView.Attach(backend);
        return new CoreWebView2Controller(webView, backend, parentWindow);
    }
}
