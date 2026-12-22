using System.Drawing;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace OpenAvalon.Web.WebView2.Core;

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
    /// Limits the web view to a part of its parent view, in the units of <see cref="CoreWebView2Controller.Bounds"/>:
    /// outside it the view is not drawn and takes no input. A host whose controls have no native views of their own
    /// clips the web view to its containers this way, as the windows of a container clip a WebView2 on Windows.
    /// </summary>
    /// <param name="controller">The web view.</param>
    /// <param name="clip">The part of the parent, or null for none.</param>
    public static void SetClip(this CoreWebView2Controller controller, Rectangle? clip)
    {
        ArgumentNullException.ThrowIfNull(controller);
        controller.Backend.SetClip(clip);
    }

    /// <summary>
    /// Gives the keyboard focus back to the parent view when the web view has it, for a host whose controls have no
    /// native views: when one of its own controls takes the focus, the keyboard must reach the host again.
    /// </summary>
    public static void ReleaseFocus(this CoreWebView2Controller controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        controller.Backend.ReleaseFocus();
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

    // A JSON string, without the reflection that trimming and NativeAOT take away.
    internal static string ToJson(string text) => "\"" + JsonEncodedText.Encode(text) + "\"";
}
