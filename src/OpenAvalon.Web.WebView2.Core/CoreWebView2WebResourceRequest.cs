using System.Collections;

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
    internal CoreWebView2WebResourceRequest(string uri, string method, Stream? content, string? headers)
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

/// <summary>Data of <see cref="CoreWebView2.NewWindowRequested"/>.</summary>
public class CoreWebView2NewWindowRequestedEventArgs : EventArgs
{
    internal CoreWebView2NewWindowRequestedEventArgs(string uri, bool isUserInitiated)
    {
        Uri = uri;
        IsUserInitiated = isUserInitiated;
    }

    /// <summary>The address the page wants in a new window.</summary>
    public string Uri { get; }

    /// <summary>Whether the user asked for it (a click on a link).</summary>
    public bool IsUserInitiated { get; }

    /// <summary>Set when the host deals with the request itself, for example by navigating a view of its own.</summary>
    public bool Handled { get; set; }
}
