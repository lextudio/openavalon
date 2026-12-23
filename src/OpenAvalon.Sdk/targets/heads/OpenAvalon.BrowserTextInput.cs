// No implicit usings: a project may turn them off, and WPF removes System.IO from them.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using LeXtudio.UI.Text.Core;
using LibreWPF.Hosting;

// Compiled into the -browser head of an OpenAvalon.Sdk single project (OpenAvalon.Heads.targets); copied from the XsgApp sample.
namespace LibreWPF.Hosting;

/// <summary>
/// The browser's input method and its text without a key (an emoji picker, dictation, a virtual keyboard), through
/// TextCore: it adds a hidden textarea to the page that has the keyboard focus and follows the caret, and this class
/// hands what arrives there to the host.
/// </summary>
/// <remarks>
/// TextCore edits a document; here the document is only the text being composed, as in LibreWPF's desktop bridge, so
/// the focused box's own text is never copied out. After each piece of final text the caret is reported back at 0, so
/// TextCore's document stays empty and a composition's ranges count from its own start (this needs TextCore 1.3.1,
/// where a selection reported while handling TextUpdating is kept).
/// </remarks>
internal sealed class BrowserTextInput
{
    private readonly LibreWpfSurfaceHost _host;
    private readonly CoreTextEditContext _context;
    private string _text = string.Empty;
    private bool _isComposing;
    private System.Windows.IInputElement? _target;
    private bool _focused;
    private System.Windows.Rect? _caret;

    private BrowserTextInput(LibreWpfSurfaceHost host, CoreTextEditContext context)
    {
        _host = host;
        _context = context;
        context.CompositionStarted += (_, _) =>
        {
            _isComposing = true;
            _target = System.Windows.Input.Keyboard.FocusedElement;
            _text = string.Empty;
        };
        context.TextUpdating += (_, e) => LibreWpfBrowserEntry.Handle(() => OnTextUpdating(e));
        context.CompositionCompleted += (_, _) => LibreWpfBrowserEntry.Handle(OnCompositionCompleted);
        context.CommandReceived += (_, e) => LibreWpfBrowserEntry.Handle(() => e.Handled = OnCommand(e.Command));
        // The page took the focus away (a click on another element, another tab): Focus takes it back.
        context.FocusRemoved += (_, _) => _focused = false;
    }

    /// <summary>The input of the page whose canvas <paramref name="canvasSelector"/> finds, or null if it is not there.</summary>
    internal static async Task<BrowserTextInput?> CreateAsync(LibreWpfSurfaceHost host, string canvasSelector)
    {
        CoreTextEditContext context = CoreTextServicesManager.GetForCurrentView().CreateEditContext();
        if (!await context.AttachToBrowserElementAsync(canvasSelector))
        {
            context.Dispose();
            return null;
        }

        var input = new BrowserTextInput(host, context);
        input.Focus();
        return input;
    }

    /// <summary>
    /// Gives the textarea the keyboard. It has it whatever WPF element is focused, since keys reach the page through
    /// it; call this from a pointer press and when the page comes to the front.
    /// </summary>
    internal void Focus()
    {
        if (_focused) return;
        _focused = true;
        _context.NotifyFocusEnter();
    }

    /// <summary>Moves the textarea to the caret (device pixels), where the input method opens its candidate window.</summary>
    internal void Update(System.Windows.Rect? caret, double scale)
    {
        if (HasLostTarget) EndComposition();
        if (caret == _caret) return;
        _caret = caret;
        if (caret is { } r) _context.NotifyCaretRectChanged(r.X / scale, r.Y / scale, 1, r.Height / scale, scale);
    }

    // The application moved the focus while text was composed: the text stays in the element it is in, and what the input
    // method still sends of it has no place any more.
    private bool HasLostTarget => _isComposing && !ReferenceEquals(_target, System.Windows.Input.Keyboard.FocusedElement);

    /// <summary>
    /// Ends a composition where it is. For a press, before the host moves the caret: the page keeps the textarea focused, so the
    /// input method would go on and replace as many characters before the new caret. It commits when the textarea loses the focus.
    /// </summary>
    internal void EndComposition()
    {
        if (!_isComposing) return;
        _context.NotifyFocusLeave();
        if (_isComposing) OnCompositionCompleted();
        _focused = false;
        Focus();
    }

    private void OnTextUpdating(CoreTextTextUpdatingEventArgs e)
    {
        if (HasLostTarget) return;
        if (!_isComposing)
        {
            // Text without a composition is final at once.
            if (e.NewText.Length > 0) _host.InsertText(e.NewText);
            ResetDocument();
            return;
        }

        int start = Math.Clamp(e.Range.StartCaretPosition, 0, _text.Length);
        int end = Math.Clamp(e.Range.EndCaretPosition, start, _text.Length);
        string text = string.Concat(_text.AsSpan(0, start), e.NewText, _text.AsSpan(end));

        // The composed text is in the box, ends at the caret and is underlined until the input method commits it.
        _host.ReplaceComposition(_text, text);
        _text = text;
        if (text.Length > 0 && _host.TextDocument() is { } document)
            _host.SetComposition(document.SelectionStart - text.Length, text.Length);
        else
            _host.SetComposition(0, 0);
    }

    // The last update put the final text (or nothing, for a composition the input method dropped) in the box.
    private void OnCompositionCompleted()
    {
        _isComposing = false;
        _target = null;
        _host.SetComposition(0, 0);
        _host.SetCompositionBeforeCaret(0);
        _text = string.Empty;
        ResetDocument();
    }

    // The final text went to the box, not to TextCore's document, which starts again empty.
    private void ResetDocument() =>
        _context.NotifySelectionChanged(new CoreTextRange { StartCaretPosition = 0, EndCaretPosition = 0 });

    // An edit without a key the page saw (a virtual keyboard's Backspace or Return).
    private bool OnCommand(string command)
    {
        switch (command)
        {
            case "deleteBackward:": Press("Back"); return true;
            case "deleteForward:": Press("Delete"); return true;
            case "insertNewline:": _host.InsertText("\n"); return true;
            default: return false;
        }
    }

    private void Press(string key)
    {
        _host.KeyDown(key, default(HardwareModifiers));
        _host.KeyUp(key, default(HardwareModifiers));
    }
}
