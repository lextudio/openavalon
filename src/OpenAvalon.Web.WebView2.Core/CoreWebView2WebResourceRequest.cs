using System.Collections;
using OpenAvalon.Web.WebView2.Core.Backends;

namespace Microsoft.Web.WebView2.Core;

/// <summary>The headers of an HTTP request; names are compared without regard to case.</summary>
public class CoreWebView2HttpRequestHeaders : IEnumerable<KeyValuePair<string, string>>
{
    private readonly List<KeyValuePair<string, string>> _headers = [];

    internal CoreWebView2HttpRequestHeaders()
    {
    }

    /// <summary>The value of a header.</summary>
    /// <exception cref="KeyNotFoundException">The request has no such header.</exception>
    public string GetHeader(string name)
    {
        int index = IndexOf(name);
        return index >= 0 ? _headers[index].Value : throw new KeyNotFoundException("The request has no header " + name);
    }

    /// <summary>Whether the request has a header.</summary>
    public bool Contains(string name) => IndexOf(name) >= 0;

    /// <summary>Adds a header or replaces its value.</summary>
    public void SetHeader(string name, string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(value);
        int index = IndexOf(name);
        if (index >= 0)
        {
            _headers[index] = new(_headers[index].Key, value); // the name as first written
        }
        else
        {
            _headers.Add(new(name, value));
        }
    }

    /// <summary>Removes a header.</summary>
    public void RemoveHeader(string name)
    {
        int index = IndexOf(name);
        if (index >= 0)
        {
            _headers.RemoveAt(index);
        }
    }

    /// <inheritdoc/>
    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _headers.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private int IndexOf(string name) => _headers.FindIndex(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>An HTTP request, made with <see cref="CoreWebView2Environment.CreateWebResourceRequest"/>.</summary>
public class CoreWebView2WebResourceRequest
{
    /// <summary>Makes a request; <see cref="CoreWebView2Environment.CreateWebResourceRequest"/> and backends do.</summary>
    public CoreWebView2WebResourceRequest(string uri, string method, Stream? content, string? headers)
    {
        Uri = uri;
        Method = method;
        Content = content;
        // One header a line, "Name: value".
        foreach (string line in (headers ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = line.IndexOf(':');
            if (colon > 0)
            {
                Headers.SetHeader(line[..colon].Trim(), line[(colon + 1)..].Trim());
            }
        }
    }

    /// <summary>The address.</summary>
    public string Uri { get; set; }

    /// <summary>The HTTP method, such as <c>GET</c> or <c>POST</c>.</summary>
    public string Method { get; set; }

    /// <summary>The body; null for none.</summary>
    public Stream? Content { get; set; }

    /// <summary>The headers.</summary>
    public CoreWebView2HttpRequestHeaders Headers { get; } = new();
}

/// <summary>Which dialog a script asks for.</summary>
public enum CoreWebView2ScriptDialogKind
{
    /// <summary><c>alert</c>.</summary>
    Alert = 0,

    /// <summary><c>confirm</c>.</summary>
    Confirm = 1,

    /// <summary><c>prompt</c>.</summary>
    Prompt = 2,

    /// <summary>The page asks before it is left.</summary>
    Beforeunload = 3,
}

/// <summary>Data of <see cref="CoreWebView2.ScriptDialogOpening"/>.</summary>
public class CoreWebView2ScriptDialogOpeningEventArgs : EventArgs
{
    internal CoreWebView2ScriptDialogOpeningEventArgs(string uri, CoreWebView2ScriptDialogKind kind, string message, string defaultText)
    {
        Uri = uri;
        Kind = kind;
        Message = message;
        DefaultText = defaultText;
        ResultText = defaultText;
    }

    internal bool IsAccepted { get; private set; }

    /// <summary>The address of the document whose script asks.</summary>
    public string Uri { get; }

    /// <summary>Which dialog.</summary>
    public CoreWebView2ScriptDialogKind Kind { get; }

    /// <summary>The text of the dialog.</summary>
    public string Message { get; }

    /// <summary>The second argument of <c>prompt</c>.</summary>
    public string DefaultText { get; }

    /// <summary>What <c>prompt</c> returns when the dialog is accepted.</summary>
    public string ResultText { get; set; }

    /// <summary>
    /// Answers OK: <c>confirm</c> returns true and <c>prompt</c> returns <see cref="ResultText"/>. Without this call
    /// they return false and null.
    /// </summary>
    public void Accept() => IsAccepted = true;
}

/// <summary>What the page asked for about the place and the looks of a new window (the third argument of <c>window.open</c>).</summary>
public class CoreWebView2WindowFeatures
{
    /// <summary>Whether <see cref="Left"/> and <see cref="Top"/> were given.</summary>
    public bool HasPosition { get; init; }

    /// <summary>Whether <see cref="Width"/> and <see cref="Height"/> were given.</summary>
    public bool HasSize { get; init; }

    /// <summary>The left edge.</summary>
    public uint Left { get; init; }

    /// <summary>The top edge.</summary>
    public uint Top { get; init; }

    /// <summary>The width.</summary>
    public uint Width { get; init; }

    /// <summary>The height.</summary>
    public uint Height { get; init; }

    /// <summary>Whether to show a menu bar.</summary>
    public bool ShouldDisplayMenuBar { get; init; }

    /// <summary>Whether to show a status bar.</summary>
    public bool ShouldDisplayStatus { get; init; }

    /// <summary>Whether to show a tool bar.</summary>
    public bool ShouldDisplayToolbar { get; init; }

    /// <summary>Whether to show scroll bars.</summary>
    public bool ShouldDisplayScrollBars { get; init; }
}

/// <summary>Data of <see cref="CoreWebView2.NewWindowRequested"/>.</summary>
public class CoreWebView2NewWindowRequestedEventArgs : WebViewDeferrableEventArgs
{
    private readonly bool _takesWindow;
    private CoreWebView2? _newWindow;

    // Of a backend that cannot connect the page with a new window.
    internal CoreWebView2NewWindowRequestedEventArgs(string uri, bool isUserInitiated)
    {
        Uri = uri;
        IsUserInitiated = isUserInitiated;
        WindowFeatures = new CoreWebView2WindowFeatures();
    }

    /// <summary>Makes the data; a backend that takes a <see cref="NewWindow"/> does.</summary>
    public CoreWebView2NewWindowRequestedEventArgs(string uri, bool isUserInitiated, CoreWebView2WindowFeatures windowFeatures)
    {
        Uri = uri;
        IsUserInitiated = isUserInitiated;
        WindowFeatures = windowFeatures;
        _takesWindow = true;
    }

    /// <summary>
    /// Set to show the page in another web view, which the scripts of this one get as the result of <c>window.open</c>. It must be
    /// made with the same options, and must not have navigated. Take a deferral to make it.
    /// </summary>
    /// <exception cref="PlatformNotSupportedException">The engine of this system cannot connect the two.</exception>
    public CoreWebView2? NewWindow
    {
        get => _newWindow;
        set => _newWindow = _takesWindow || value == null
            ? value
            : throw new PlatformNotSupportedException("The web view of this system does not take a new window.");
    }

    /// <summary>What the page asked for about the window.</summary>
    public CoreWebView2WindowFeatures WindowFeatures { get; }

    /// <summary>The address the page wants in a new window.</summary>
    public string Uri { get; }

    /// <summary>Whether the user asked for it (a click on a link).</summary>
    public bool IsUserInitiated { get; }

    /// <summary>Set when the host deals with the request itself, for example by navigating a view of its own.</summary>
    public bool Handled { get; set; }
}
