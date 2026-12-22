namespace Microsoft.Web.WebView2.Core;

/// <summary>Which process of the engine failed.</summary>
public enum CoreWebView2ProcessFailedKind
{
    /// <summary>The main process ended: the web view is of no more use.</summary>
    BrowserProcessExited = 0,
    /// <summary>The process of the page ended; the engine shows an error page.</summary>
    RenderProcessExited = 1,
    /// <summary>The process of the page does not answer.</summary>
    RenderProcessUnresponsive = 2,
    /// <summary>The process of a frame ended.</summary>
    FrameRenderProcessExited = 3,
    /// <summary>A helper ended; the engine starts another.</summary>
    UtilityProcessExited = 4,
    /// <summary>The helper of the sandbox ended.</summary>
    SandboxHelperProcessExited = 5,
    /// <summary>The process that draws ended; the engine starts another.</summary>
    GpuProcessExited = 6,
    /// <summary>The process of a plug-in ended.</summary>
    PpapiPluginProcessExited = 7,
    /// <summary>The broker of the plug-ins ended.</summary>
    PpapiBrokerProcessExited = 8,
    /// <summary>Another process ended.</summary>
    UnknownProcessExited = 9,
}

/// <summary>Data of <see cref="CoreWebView2.ProcessFailed"/>.</summary>
public class CoreWebView2ProcessFailedEventArgs : EventArgs
{
    internal CoreWebView2ProcessFailedEventArgs(CoreWebView2ProcessFailedKind kind) => ProcessFailedKind = kind;

    /// <summary>Which process.</summary>
    public CoreWebView2ProcessFailedKind ProcessFailedKind { get; }
}
