using System.Text.Json;

namespace Microsoft.Web.WebView2.Core;

/// <summary>Data of the event a control raises when its <see cref="CoreWebView2"/> is there, or could not be made.</summary>
public class CoreWebView2InitializationCompletedEventArgs : EventArgs
{
    /// <summary>Makes the data; a control of a UI framework does.</summary>
    public CoreWebView2InitializationCompletedEventArgs(Exception? initializationException = null) =>
        InitializationException = initializationException;

    /// <summary>Whether the web view is there.</summary>
    public bool IsSuccess => InitializationException == null;

    /// <summary>Why it is not.</summary>
    public Exception? InitializationException { get; }
}

/// <summary>Data of <see cref="CoreWebView2Controller.MoveFocusRequested"/>.</summary>
public class CoreWebView2MoveFocusRequestedEventArgs : EventArgs
{
    internal CoreWebView2MoveFocusRequestedEventArgs(CoreWebView2MoveFocusReason reason) => Reason = reason;

    /// <summary>Which way the focus leaves: <see cref="CoreWebView2MoveFocusReason.Next"/> past the last element of the
    /// page, <see cref="CoreWebView2MoveFocusReason.Previous"/> before the first.</summary>
    public CoreWebView2MoveFocusReason Reason { get; }

    /// <summary>Set when the host has moved the focus; otherwise it stays in the web view and goes round the page.</summary>
    public bool Handled { get; set; }
}

/// <summary>Why a navigation failed.</summary>
public enum CoreWebView2WebErrorStatus
{
    /// <summary>No error, or one the engine does not classify.</summary>
    Unknown = 0,
    /// <summary>The certificate is for another host name.</summary>
    CertificateCommonNameIsIncorrect = 1,
    /// <summary>The certificate has expired.</summary>
    CertificateExpired = 2,
    /// <summary>The client certificate has errors.</summary>
    ClientCertificateContainsErrors = 3,
    /// <summary>The certificate was revoked.</summary>
    CertificateRevoked = 4,
    /// <summary>The certificate is not valid.</summary>
    CertificateIsInvalid = 5,
    /// <summary>The host cannot be reached.</summary>
    ServerUnreachable = 6,
    /// <summary>The connection timed out.</summary>
    Timeout = 7,
    /// <summary>The server's answer was not valid HTTP.</summary>
    ErrorHttpInvalidServerResponse = 8,
    /// <summary>The connection was aborted.</summary>
    ConnectionAborted = 9,
    /// <summary>The connection was reset.</summary>
    ConnectionReset = 10,
    /// <summary>The network connection was lost.</summary>
    Disconnected = 11,
    /// <summary>No connection could be made.</summary>
    CannotConnect = 12,
    /// <summary>The host name has no address.</summary>
    HostNameNotResolved = 13,
    /// <summary>The navigation was cancelled.</summary>
    OperationCanceled = 14,
    /// <summary>A redirect failed.</summary>
    RedirectFailed = 15,
    /// <summary>Another error.</summary>
    UnexpectedError = 16,
    /// <summary>The server needs credentials.</summary>
    ValidAuthenticationCredentialsRequired = 17,
    /// <summary>The proxy needs credentials.</summary>
    ValidProxyAuthenticationRequired = 18,
}

/// <summary>Data of <see cref="CoreWebView2.NavigationStarting"/>.</summary>
public class CoreWebView2NavigationStartingEventArgs : EventArgs
{
    internal CoreWebView2NavigationStartingEventArgs(ulong navigationId, string uri, bool isUserInitiated, bool isRedirected)
    {
        NavigationId = navigationId;
        Uri = uri;
        IsUserInitiated = isUserInitiated;
        IsRedirected = isRedirected;
    }

    /// <summary>The address being loaded.</summary>
    public string Uri { get; }

    /// <summary>Whether the user started it (a click on a link) rather than a script or the host.</summary>
    public bool IsUserInitiated { get; }

    /// <summary>Whether it is a redirect of an earlier request.</summary>
    public bool IsRedirected { get; }

    /// <summary>Set to stop the navigation.</summary>
    public bool Cancel { get; set; }

    /// <summary>The same number in every event of one navigation.</summary>
    public ulong NavigationId { get; }
}

/// <summary>Data of <see cref="CoreWebView2.SourceChanged"/>.</summary>
public class CoreWebView2SourceChangedEventArgs : EventArgs
{
    internal CoreWebView2SourceChangedEventArgs(bool isNewDocument) => IsNewDocument = isNewDocument;

    /// <summary>False for a move inside one document (a fragment, the History API).</summary>
    public bool IsNewDocument { get; }
}

/// <summary>Data of <see cref="CoreWebView2.ContentLoading"/>.</summary>
public class CoreWebView2ContentLoadingEventArgs : EventArgs
{
    internal CoreWebView2ContentLoadingEventArgs(ulong navigationId, bool isErrorPage)
    {
        NavigationId = navigationId;
        IsErrorPage = isErrorPage;
    }

    /// <summary>Whether the document is the engine's error page.</summary>
    public bool IsErrorPage { get; }

    /// <summary>The same number in every event of one navigation.</summary>
    public ulong NavigationId { get; }
}

/// <summary>Data of <see cref="CoreWebView2.NavigationCompleted"/>.</summary>
public class CoreWebView2NavigationCompletedEventArgs : EventArgs
{
    internal CoreWebView2NavigationCompletedEventArgs(
        ulong navigationId, bool isSuccess, int httpStatusCode, CoreWebView2WebErrorStatus webErrorStatus)
    {
        NavigationId = navigationId;
        IsSuccess = isSuccess;
        HttpStatusCode = httpStatusCode;
        WebErrorStatus = webErrorStatus;
    }

    /// <summary>Whether the document loaded.</summary>
    public bool IsSuccess { get; }

    /// <summary>Why it did not load.</summary>
    public CoreWebView2WebErrorStatus WebErrorStatus { get; }

    /// <summary>The HTTP status of the answer; 0 without one.</summary>
    public int HttpStatusCode { get; }

    /// <summary>The same number in every event of one navigation.</summary>
    public ulong NavigationId { get; }
}

/// <summary>Data of <see cref="CoreWebView2.WebMessageReceived"/>.</summary>
public class CoreWebView2WebMessageReceivedEventArgs : EventArgs
{
    internal CoreWebView2WebMessageReceivedEventArgs(string source, string webMessageAsJson)
    {
        Source = source;
        WebMessageAsJson = webMessageAsJson;
    }

    /// <summary>The address of the document that sent the message.</summary>
    public string Source { get; }

    /// <summary>The message's value as JSON text.</summary>
    public string WebMessageAsJson { get; }

    /// <summary>The message's value when the page posted a string.</summary>
    /// <exception cref="ArgumentException">The page posted something other than a string.</exception>
    public string TryGetWebMessageAsString()
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(WebMessageAsJson);
            if (document.RootElement.ValueKind == JsonValueKind.String)
            {
                return document.RootElement.GetString()!;
            }
        }
        catch (JsonException)
        {
        }

        throw new ArgumentException("The message is not a string.");
    }
}
