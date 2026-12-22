using OpenAvalon.Web.WebView2.Core.Backends;

namespace Microsoft.Web.WebView2.Core
{
    /// <summary>How far a download is.</summary>
    public enum CoreWebView2DownloadState
    {
        /// <summary>It runs.</summary>
        InProgress = 0,
        /// <summary>It stopped (see <see cref="CoreWebView2DownloadOperation.InterruptReason"/>); some can be resumed.</summary>
        Interrupted = 1,
        /// <summary>The file is there.</summary>
        Completed = 2,
    }

    /// <summary>Why a download stopped.</summary>
    public enum CoreWebView2DownloadInterruptReason
    {
        /// <summary>It did not.</summary>
        None = 0,
        /// <summary>The file could not be written.</summary>
        FileFailed = 1,
        /// <summary>The file may not be written.</summary>
        FileAccessDenied = 2,
        /// <summary>The disk is full.</summary>
        FileNoSpace = 3,
        /// <summary>The name is too long.</summary>
        FileNameTooLong = 4,
        /// <summary>The file is too large for the disk.</summary>
        FileTooLarge = 5,
        /// <summary>The file was found to be harmful.</summary>
        FileMalicious = 6,
        /// <summary>The file was in use for the moment.</summary>
        FileTransientError = 7,
        /// <summary>A policy forbids the file.</summary>
        FileBlockedByPolicy = 8,
        /// <summary>The check of the file failed.</summary>
        FileSecurityCheckFailed = 9,
        /// <summary>The file is shorter than the part already loaded.</summary>
        FileTooShort = 10,
        /// <summary>The part already loaded has changed.</summary>
        FileHashMismatch = 11,
        /// <summary>The network failed.</summary>
        NetworkFailed = 12,
        /// <summary>The network did not answer in time.</summary>
        NetworkTimeout = 13,
        /// <summary>The network is gone.</summary>
        NetworkDisconnected = 14,
        /// <summary>The server is down.</summary>
        NetworkServerDown = 15,
        /// <summary>The request was not valid.</summary>
        NetworkInvalidRequest = 16,
        /// <summary>The server failed.</summary>
        ServerFailed = 17,
        /// <summary>The server cannot resume.</summary>
        ServerNoRange = 18,
        /// <summary>The server does not have the file.</summary>
        ServerBadContent = 19,
        /// <summary>The server wants credentials.</summary>
        ServerUnauthorized = 20,
        /// <summary>The certificate of the server is bad.</summary>
        ServerCertificateProblem = 21,
        /// <summary>The server forbids the file.</summary>
        ServerForbidden = 22,
        /// <summary>The server answered something else.</summary>
        ServerUnexpectedResponse = 23,
        /// <summary>The length is not the one the server told.</summary>
        ServerContentLengthMismatch = 24,
        /// <summary>The server redirected to another origin.</summary>
        ServerCrossOriginRedirect = 25,
        /// <summary>The user or the host cancelled it.</summary>
        UserCanceled = 26,
        /// <summary>The application ended.</summary>
        UserShutdown = 27,
        /// <summary>The user or the host paused it.</summary>
        UserPaused = 28,
        /// <summary>The process that downloads crashed.</summary>
        DownloadProcessCrashed = 29,
    }

    /// <summary>A download.</summary>
    public class CoreWebView2DownloadOperation
    {
        private readonly IWebViewDownload _download;

        /// <summary>Makes the operation; a backend does.</summary>
        public CoreWebView2DownloadOperation(IWebViewDownload download)
        {
            _download = download;
            download.Changed = change => (change switch
            {
                WebViewDownloadChange.BytesReceived => BytesReceivedChanged,
                WebViewDownloadChange.EstimatedEndTime => EstimatedEndTimeChanged,
                _ => StateChanged,
            })?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>The address of the file.</summary>
        public string Uri => _download.Uri;

        /// <summary>The <c>Content-Disposition</c> header.</summary>
        public string ContentDisposition => _download.ContentDisposition;

        /// <summary>The MIME type.</summary>
        public string MimeType => _download.MimeType;

        /// <summary>The size, or null where the server does not tell.</summary>
        public ulong? TotalBytesToReceive => _download.TotalBytesToReceive;

        /// <summary>How much is there.</summary>
        public long BytesReceived => _download.BytesReceived;

        /// <summary>When it will be done, as far as the engine can tell.</summary>
        public DateTime EstimatedEndTime => _download.EstimatedEndTime;

        /// <summary>Where the file goes.</summary>
        public string ResultFilePath => _download.ResultFilePath;

        /// <summary>How far it is.</summary>
        public CoreWebView2DownloadState State => _download.State;

        /// <summary>Why it stopped.</summary>
        public CoreWebView2DownloadInterruptReason InterruptReason => _download.InterruptReason;

        /// <summary>Whether <see cref="Resume"/> can go on with it.</summary>
        public bool CanResume => _download.CanResume;

        /// <summary><see cref="BytesReceived"/> changed.</summary>
        public event EventHandler<object>? BytesReceivedChanged;

        /// <summary><see cref="EstimatedEndTime"/> changed.</summary>
        public event EventHandler<object>? EstimatedEndTimeChanged;

        /// <summary><see cref="State"/> changed.</summary>
        public event EventHandler<object>? StateChanged;

        /// <summary>Ends it and removes the file.</summary>
        public void Cancel() => _download.Cancel();

        /// <summary>Stops it for now.</summary>
        public void Pause() => _download.Pause();

        /// <summary>Goes on after <see cref="Pause"/>, or after a stop that allows it.</summary>
        public void Resume() => _download.Resume();
    }

    /// <summary>Data of <see cref="CoreWebView2.DownloadStarting"/>.</summary>
    public class CoreWebView2DownloadStartingEventArgs : WebViewDeferrableEventArgs
    {
        /// <summary>Makes the data; a backend does.</summary>
        public CoreWebView2DownloadStartingEventArgs(CoreWebView2DownloadOperation operation, string resultFilePath)
        {
            DownloadOperation = operation;
            ResultFilePath = resultFilePath;
        }

        /// <summary>The download.</summary>
        public CoreWebView2DownloadOperation DownloadOperation { get; }

        /// <summary>Set to refuse it.</summary>
        public bool Cancel { get; set; }

        /// <summary>The whole path of the file. A handler may choose another; its folder has to exist.</summary>
        public string ResultFilePath { get; set; }

        /// <summary>Set to hide the engine's own list of downloads.</summary>
        public bool Handled { get; set; }
    }
}

namespace OpenAvalon.Web.WebView2.Core.Backends
{
    /// <summary>What changed about a download.</summary>
    public enum WebViewDownloadChange
    {
        /// <summary>The bytes received.</summary>
        BytesReceived,
        /// <summary>The estimated end.</summary>
        EstimatedEndTime,
        /// <summary>The state.</summary>
        State,
    }

    /// <summary>A download of a backend; the members are those of <see cref="Microsoft.Web.WebView2.Core.CoreWebView2DownloadOperation"/>.</summary>
    public interface IWebViewDownload
    {
        /// <summary>Called by the backend, on the thread of the web view.</summary>
        Action<WebViewDownloadChange>? Changed { get; set; }

        /// <summary>The address of the file.</summary>
        string Uri { get; }

        /// <summary>The header.</summary>
        string ContentDisposition { get; }

        /// <summary>The MIME type.</summary>
        string MimeType { get; }

        /// <summary>The size, or null.</summary>
        ulong? TotalBytesToReceive { get; }

        /// <summary>How much is there.</summary>
        long BytesReceived { get; }

        /// <summary>When it will be done.</summary>
        DateTime EstimatedEndTime { get; }

        /// <summary>Where the file goes.</summary>
        string ResultFilePath { get; }

        /// <summary>How far it is.</summary>
        Microsoft.Web.WebView2.Core.CoreWebView2DownloadState State { get; }

        /// <summary>Why it stopped.</summary>
        Microsoft.Web.WebView2.Core.CoreWebView2DownloadInterruptReason InterruptReason { get; }

        /// <summary>Whether it can go on.</summary>
        bool CanResume { get; }

        /// <summary>Ends it.</summary>
        void Cancel();

        /// <summary>Stops it for now.</summary>
        void Pause();

        /// <summary>Goes on.</summary>
        void Resume();
    }
}
