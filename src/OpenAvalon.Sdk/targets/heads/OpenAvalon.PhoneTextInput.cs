// No implicit usings: a project may turn them off.
using System;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
    // The text as the keyboard knows it.
    private TextDocumentState? _reported;
    private TextBoxBase? _box;
    // The keyboard's own edit is under way.
    private bool _editing;
    // The keyboard is being told of a change that ends its composition.
    private bool _ending;

    /// <param name="host">The host of the focused element.</param>
    /// <param name="beforeEdit">Called before each edit of the keyboard, for the keys that came before it (Android).</param>
    internal PhoneTextInput(LibreWpfSurfaceHost host, Action? beforeEdit = null)
    {
        _host = host;
        _context.IsInputActive = () =>
        {
            // UIKit first finishes what it has queued, which composes the old text again.
            if (_ending) return false;
            beforeEdit?.Invoke();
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
        _context.SelectionUpdating += (_, e) => Edit(() => _host.SelectTextRange(e.NewStart, e.NewLength));
        _context.CompositionStarted += (_, _) =>
        {
            IsComposing = true;
            _unseen = "";
        };
        _context.CompositionCompleted += (_, _) =>
        {
            IsComposing = false;
            _unseen = "";
            _host.SetCompositionBeforeCaret(0);
        };
        // The text being composed is underlined, as the platform's own text views do it.
        _context.FormatUpdating += (_, e) =>
            _host.SetComposition(e.Range.StartCaretPosition, e.Range.EndCaretPosition - e.Range.StartCaretPosition);
        _context.TextUpdating += (_, e) => Edit(() => OnTextUpdating(e));
        _context.CommandReceived += (_, e) => Edit(() => e.Handled = OnCommand(e.Command));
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
        Follow(options == null ? null : Keyboard.FocusedElement as TextBoxBase);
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
    /// Tells the keyboard about a change it did not make (a tap moved the caret, a button cleared the box), which also ends
    /// its composition. Called every frame, and at once when the text box changes during a composition: a keyboard that is
    /// told later, even before its next edit, puts what it was composing back into the text.
    /// </summary>
    internal void Sync()
    {
        TextDocumentState? document = _host.TextDocument();
        if (document == _reported) return;
        _reported = document;
        bool nested = _ending;
        _ending = IsComposing;
        try
        {
            _context.NotifySelectionChanged(new CoreTextRange
            {
                StartCaretPosition = document?.SelectionStart ?? 0,
                EndCaretPosition = document?.SelectionEnd ?? 0,
            });
        }
        finally
        {
            _ending = nested;
        }
    }

    /// <summary>
    /// The caret of an element whose text the keyboard does not see may have moved: what is being composed stays where it is.
    /// The keyboard would replace as many characters before the new caret otherwise.
    /// </summary>
    internal void EndUnseenComposition()
    {
        if (IsComposing && _host.TextDocument() == null) _context.EndComposition();
    }

    public void Dispose()
    {
        Follow(null);
        _context.Dispose();
    }

    private void Follow(TextBoxBase? box)
    {
        if (ReferenceEquals(box, _box)) return;
        if (_box != null)
        {
            _box.TextChanged -= OnBoxChanged;
            _box.SelectionChanged -= OnBoxChanged;
        }
        _box = box;
        if (box != null)
        {
            box.TextChanged += OnBoxChanged;
            box.SelectionChanged += OnBoxChanged;
        }
    }

    private void OnBoxChanged(object sender, System.Windows.RoutedEventArgs e)
    {
        // The focus may be on its way to another element: the next frame tells the keyboard.
        if (IsComposing && !_editing && ReferenceEquals(Keyboard.FocusedElement, _box)) Sync();
    }

    private void Edit(Action edit)
    {
        bool nested = _editing;
        _editing = true;
        try
        {
            edit();
        }
        finally
        {
            _editing = nested;
            // The keyboard knows the text that its edit left.
            if (!nested) _reported = _host.TextDocument();
        }
    }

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
