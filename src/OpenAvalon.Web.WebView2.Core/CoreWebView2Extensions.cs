using System.Drawing;
using Microsoft.Web.WebView2.Core;

namespace LeXtudio.Web.WebView2.Core;

/// <summary>
/// What Microsoft's assembly does not have, for hosts that are UI frameworks: a call that returns only when the web view
/// has answered (the <c>InvokeScript</c> of a WebBrowser control is synchronous), and the size of the parent view.
/// </summary>
public static class CoreWebView2Extensions
{
    /// <summary>
    /// The size of the parent view in the units that <see cref="CoreWebView2Controller.Bounds"/> counts in (points on
    /// macOS and iOS), for a host that lays out in other units.
    /// </summary>
    public static Size GetParentSize(this CoreWebView2Controller controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        return controller.Backend.GetParentSize();
    }

    /// <summary>
    /// <see cref="CoreWebView2.ExecuteScriptAsync"/>, returning when the script has run. The events of the platform
    /// go on while it waits, so other handlers of the host may run before it returns.
    /// </summary>
    /// <returns>The value of the script as JSON.</returns>
    /// <exception cref="InvalidOperationException">
    /// A script of the page waits for the host (inside a <see cref="CoreWebView2.ScriptDialogOpening"/> handler): the
    /// page runs nothing until that handler returns.
    /// </exception>
    public static string ExecuteScript(this CoreWebView2 webView, string javaScript)
    {
        ArgumentNullException.ThrowIfNull(webView);
        return webView.ExecuteScriptAndWait(javaScript);
    }
}
