using System.Collections;
using OpenAvalon.Web.WebView2.Core.Backends;

namespace Microsoft.Web.WebView2.Core;

/// <summary>What a page loads something as.</summary>
public enum CoreWebView2WebResourceContext
{
    /// <summary>Anything; for a filter.</summary>
    All = 0,
    /// <summary>A document.</summary>
    Document = 1,
    /// <summary>A style sheet.</summary>
    Stylesheet = 2,
    /// <summary>An image.</summary>
    Image = 3,
    /// <summary>Sound or video.</summary>
    Media = 4,
    /// <summary>A font.</summary>
    Font = 5,
    /// <summary>A script.</summary>
    Script = 6,
    /// <summary>The answer to an XMLHttpRequest.</summary>
    XmlHttpRequest = 7,
    /// <summary>The answer to <c>fetch</c>.</summary>
    Fetch = 8,
    /// <summary>The text of a video.</summary>
    TextTrack = 9,
    /// <summary>A stream of events.</summary>
    EventSource = 10,
    /// <summary>A web socket.</summary>
    Websocket = 11,
    /// <summary>The manifest of a web application.</summary>
    Manifest = 12,
    /// <summary>A signed exchange.</summary>
    SignedExchange = 13,
    /// <summary>A ping.</summary>
    Ping = 14,
    /// <summary>A report about the content security policy.</summary>
    CspViolationReport = 15,
    /// <summary>Something else.</summary>
    Other = 16,
}

/// <summary>The headers of an HTTP response; names are compared without regard to case and may repeat.</summary>
public class CoreWebView2HttpResponseHeaders : IEnumerable<KeyValuePair<string, string>>
{
    private readonly List<KeyValuePair<string, string>> _headers = [];

    internal CoreWebView2HttpResponseHeaders()
    {
    }

    /// <summary>Adds a header.</summary>
    public void AppendHeader(string name, string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(value);
        _headers.Add(new(name, value));
    }

    /// <summary>Whether the response has a header.</summary>
    public bool Contains(string name) => _headers.Exists(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The first value of a header.</summary>
    /// <exception cref="KeyNotFoundException">The response has no such header.</exception>
    public string GetHeader(string name)
    {
        int index = _headers.FindIndex(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? _headers[index].Value : throw new KeyNotFoundException("The response has no header " + name);
    }

    /// <inheritdoc/>
    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _headers.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>An HTTP response the host gives in place of the server, made with <see cref="CoreWebView2Environment.CreateWebResourceResponse"/>.</summary>
public class CoreWebView2WebResourceResponse
{
    internal CoreWebView2WebResourceResponse(Stream? content, int statusCode, string reasonPhrase, string? headers)
    {
        Content = content;
        StatusCode = statusCode;
        ReasonPhrase = reasonPhrase;
        foreach (string line in (headers ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = line.IndexOf(':');
            if (colon > 0)
            {
                Headers.AppendHeader(line[..colon].Trim(), line[(colon + 1)..].Trim());
            }
        }
    }

    /// <summary>The body, read to its end when the handlers are done; null for none.</summary>
    public Stream? Content { get; set; }

    /// <summary>The headers.</summary>
    public CoreWebView2HttpResponseHeaders Headers { get; } = new();

    /// <summary>The HTTP status.</summary>
    public int StatusCode { get; set; }

    /// <summary>The text of the status.</summary>
    public string ReasonPhrase { get; set; }
}

/// <summary>Data of <see cref="CoreWebView2.WebResourceRequested"/>.</summary>
public class CoreWebView2WebResourceRequestedEventArgs : WebViewDeferrableEventArgs
{
    /// <summary>Makes the data; a backend does.</summary>
    public CoreWebView2WebResourceRequestedEventArgs(CoreWebView2WebResourceRequest request, CoreWebView2WebResourceContext resourceContext)
    {
        Request = request;
        ResourceContext = resourceContext;
    }

    /// <summary>The request. A change of it goes to the server.</summary>
    public CoreWebView2WebResourceRequest Request { get; }

    /// <summary>What the page loads it as.</summary>
    public CoreWebView2WebResourceContext ResourceContext { get; }

    /// <summary>Set to answer in place of the server.</summary>
    public CoreWebView2WebResourceResponse? Response { get; set; }
}
