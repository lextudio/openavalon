// No implicit usings: a project may turn them off.
using System;
using LeXtudio.UI.Text.Core;

// Compiled into the iOS and Android heads of an OpenAvalon.Sdk single project (LibreWPF.Sdk.SingleProject.targets).
namespace LibreWPF.Hosting;

/// <summary>
/// The on-screen keyboard of a phone and its input methods, through TextCore: it talks to the platform's keyboard for the
/// view that shows WPF, and this class carries out on the focused element what the keyboard asks for.
/// </summary>
/// <remarks>
/// The keyboard sees the text of a TextBox (<see cref="LibreWpfSurfaceHost.TextDocument"/>), so it corrects words and
/// composes over them. Of any other element, such as a password box or a code editor, it knows only the text it is
/// composing, which ends at the WPF caret.
/// </remarks>
internal sealed class PhoneTextInput : IDisposable
{
    private readonly LibreWpfSurfaceHost _host;
    private readonly CoreTextEditContext _context = CoreTextServicesManager.GetForCurrentView().CreateEditContext();
    // What is being composed in an element whose text the keyboard does not see.
    private string _unseen = "";
    private TextDocumentState? _reported;

    /// <param name="host">The host of the focused element.</param>
    /// <param name="beforeEdit">Called before each edit of the keyboard, for the keys that came before it (Android).</param>
    internal PhoneTextInput(LibreWpfSurfaceHost host, Action? beforeEdit = null)
    {
        _host = host;
        // TextCore asks before each edit of the keyboard. The application may have changed the text since the last frame: the
        // edit would then go to where the composition was before that.
        _context.IsInputActive = () =>
        {
            beforeEdit?.Invoke();
            Sync();
            return true;
        };
        _context.TextRequested += (_, e) =>
        {
            if (_host.TextDocument() is { } document) e.Request.Text = document.Text;
        };
        _context.SelectionRequested += (_, e) =>
        {
            if (_host.TextDocument() is not { } document) return;
            e.Request.StartCaretPosition = document.SelectionStart;
            e.Request.EndCaretPosition = document.SelectionEnd;
        };
        _context.SelectionUpdating += (_, e) => _host.SelectTextRange(e.NewStart, e.NewLength);
        _context.CompositionStarted += (_, _) =>
        {
            IsComposing = true;
            _unseen = "";
        };
        _context.CompositionCompleted += (_, _) =>
        {
            IsComposing = false;
            _unseen = "";
        };
        // The text being composed is underlined, as the platform's own text views do it.
        _context.FormatUpdating += (_, e) =>
            _host.SetComposition(e.Range.StartCaretPosition, e.Range.EndCaretPosition - e.Range.StartCaretPosition);
        _context.TextUpdating += (_, e) => OnTextUpdating(e);
        _context.CommandReceived += (_, e) => e.Handled = OnCommand(e.Command);
    }

    /// <summary>To attach to the view, and for what the view answers the platform.</summary>
    internal CoreTextEditContext Context => _context;

    /// <summary>An input method composes text in the focused element.</summary>
    internal bool IsComposing { get; private set; }

    /// <summary>The keyboard typed or composed text: raised once for each, not for the correction of a word before the caret.</summary>
    internal event Action? Typed;

    /// <summary>Shows the keyboard for the focused element, adapts it to another one, or hides it (null).</summary>
    internal void SetOptions(TextInputOptions? options)
    {
        _reported = _host.TextDocument();
        if (options == null)
        {
            _context.NotifyFocusLeave();
            return;
        }
        _context.InputScope = options switch
        {
            { Password: true } => CoreTextInputScope.Password,
            { Scope: TextInputScope.Number } => CoreTextInputScope.Number,
            { Scope: TextInputScope.Phone } => CoreTextInputScope.TelephoneNumber,
            { Scope: TextInputScope.Email } => CoreTextInputScope.EmailAddress,
            { Scope: TextInputScope.Url } => CoreTextInputScope.Url,
            _ => CoreTextInputScope.Text,
        };
        _context.IsTextPredictionEnabled = options.Scope != TextInputScope.Code;
        _context.AcceptsReturn = options.Multiline;
        _context.NotifyFocusEnter();
    }

    /// <summary>
    /// Called every frame and before each edit: tells the keyboard about a change it did not make (a tap moved the caret, a
    /// button cleared the box), which also ends its composition.
    /// </summary>
    internal void Sync()
    {
        TextDocumentState? document = _host.TextDocument();
        if (document == _reported) return;
        _reported = document;
        _context.NotifySelectionChanged(new CoreTextRange
        {
            StartCaretPosition = document?.SelectionStart ?? 0,
            EndCaretPosition = document?.SelectionEnd ?? 0,
        });
    }

    /// <summary>
    /// The caret of an element whose text the keyboard does not see may have moved: what is being composed stays where it is.
    /// The keyboard would replace as many characters before the new caret otherwise.
    /// </summary>
    internal void EndUnseenComposition()
    {
        if (IsComposing && _host.TextDocument() == null) _context.EndComposition();
    }

    public void Dispose() => _context.Dispose();

    private void OnTextUpdating(CoreTextTextUpdatingEventArgs e)
    {
        int start = e.Range.StartCaretPosition, end = e.Range.EndCaretPosition;
        bool typed = true;
        if (_host.TextDocument() is { } document)
        {
            typed = IsComposing || (start == document.SelectionStart && end == document.SelectionEnd);
            _host.ReplaceTextRange(start, end - start, e.NewText);
            // The caret is behind the new text now. The keyboard may want it elsewhere, such as within a phrase it converts.
            int caret = start + e.NewText.Length;
            int selectionStart = e.NewSelection.StartCaretPosition, selectionEnd = e.NewSelection.EndCaretPosition;
            if (selectionStart != caret || selectionEnd != caret) _host.SelectTextRange(selectionStart, selectionEnd - selectionStart);
        }
        else if (IsComposing)
        {
            _host.ReplaceComposition(_unseen, e.NewText);
            _unseen = e.NewText;
        }
        else
        {
            _host.InsertText(e.NewText);
        }
        if (typed) Typed?.Invoke();
    }

    private bool OnCommand(string command)
    {
        switch (command)
        {
            case "deleteBackward:":
                _host.DeleteBackward();
                return true;
            case "deleteForward:":
                _host.SendKey("Delete");
                return true;
            case "insertNewline:":
                _host.SendKey("Enter");
                Typed?.Invoke();
                return true;
            default:
                return false;
        }
    }
}
