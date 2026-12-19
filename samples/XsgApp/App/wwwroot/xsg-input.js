// Browser input -> XsgBrowser.Program (coordinates in device pixels).
// Mouse, wheel, keys and paste. The keyboard focus is on the hidden textarea that TextCore adds to the page
// (Platforms/Browser/BrowserTextInput.cs), which takes the input method and text without a key; key and paste
// events arrive on it and bubble to the document, where they are read here.
const mac = /Mac|iPhone|iPad/.test(navigator.platform);

// Shift 1, Control 2, Alt 4, Windows 8. Command is Control on a Mac, so that Cmd+C, Cmd+V and Cmd+A are WPF's shortcuts.
const modifiers = e => (e.shiftKey ? 1 : 0) | (e.ctrlKey || (mac && e.metaKey) ? 2 : 0) | (e.altKey ? 4 : 0) |
  (!mac && e.metaKey ? 8 : 0);

const named = {
  Enter: 'Enter', NumpadEnter: 'Enter', Backspace: 'Back', Tab: 'Tab', Escape: 'Escape', Space: 'Space',
  ArrowLeft: 'Left', ArrowRight: 'Right', ArrowUp: 'Up', ArrowDown: 'Down', Delete: 'Delete', Insert: 'Insert',
  Home: 'Home', End: 'End', PageUp: 'PageUp', PageDown: 'PageDown', CapsLock: 'CapsLock', ContextMenu: 'Apps',
  ShiftLeft: 'LeftShift', ShiftRight: 'RightShift', ControlLeft: 'LeftCtrl', ControlRight: 'RightCtrl',
  AltLeft: 'LeftAlt', AltRight: 'RightAlt', MetaLeft: mac ? 'LeftCtrl' : 'LWin', MetaRight: mac ? 'RightCtrl' : 'RWin',
  Minus: 'OemMinus', Equal: 'OemPlus', Comma: 'OemComma', Period: 'OemPeriod', Slash: 'OemQuestion',
  Semicolon: 'OemSemicolon', Quote: 'OemQuotes', BracketLeft: 'OemOpenBrackets', BracketRight: 'OemCloseBrackets',
  Backslash: 'OemPipe', Backquote: 'OemTilde', NumpadAdd: 'Add', NumpadSubtract: 'Subtract',
  NumpadMultiply: 'Multiply', NumpadDivide: 'Divide', NumpadDecimal: 'Decimal',
};

// The name of the WPF Key: the letter the layout types, else the physical key.
function keyName(e) {
  if (/^[a-zA-Z]$/.test(e.key)) return e.key.toUpperCase();
  if (/^Key[A-Z]$/.test(e.code)) return e.code.slice(3);
  if (/^Digit\d$/.test(e.code)) return 'D' + e.code.slice(5);
  if (/^Numpad\d$/.test(e.code)) return 'NumPad' + e.code.slice(6);
  if (/^F\d{1,2}$/.test(e.code)) return e.code;
  return named[e.code] || null;
}

export function install(selector) {
  const canvas = document.querySelector(selector);
  globalThis.getDotnetRuntime(0).getAssemblyExports('Xsg.dll').then(exports => {
    const app = exports.XsgBrowser.Program;
    const at = e => {
      const r = canvas.getBoundingClientRect();
      const s = globalThis.devicePixelRatio || 1;
      return [(e.clientX - r.left) * s, (e.clientY - r.top) * s];
    };
    // Mouse buttons: 1 left, 2 right, 3 middle.
    const button = e => e.button === 2 ? 2 : e.button === 1 ? 3 : 1;
    const isMouse = e => e.pointerType === 'mouse';

    canvas.addEventListener('pointerdown', e => {
      canvas.setPointerCapture(e.pointerId);
      const [x, y] = at(e);
      if (isMouse(e)) app.Mouse(1, x, y, button(e), modifiers(e)); else app.Pointer(0, x, y);
      e.preventDefault();
    });
    canvas.addEventListener('pointermove', e => {
      const [x, y] = at(e);
      if (isMouse(e)) app.Mouse(0, x, y, 0, modifiers(e)); else app.Pointer(1, x, y);
    });
    canvas.addEventListener('pointerup', e => {
      const [x, y] = at(e);
      if (isMouse(e)) app.Mouse(2, x, y, button(e), modifiers(e)); else app.Pointer(2, x, y);
    });
    canvas.addEventListener('pointercancel', () => app.Pointer(3, 0, 0));
    canvas.addEventListener('pointerleave', e => { if (isMouse(e)) app.Mouse(3, 0, 0, 0, 0); else app.Pointer(3, 0, 0); });
    canvas.addEventListener('contextmenu', e => e.preventDefault());
    canvas.addEventListener('wheel', e => {
      const [x, y] = at(e);
      // One notch of a wheel is 100 pixels or 3 lines; up (negative deltaY) is away from the user.
      const unit = e.deltaMode === 1 ? 3 : e.deltaMode === 2 ? 1 : 100;
      app.Wheel(x, y, -e.deltaY / unit, modifiers(e));
      e.preventDefault();
    }, { passive: false });

    document.addEventListener('keydown', e => {
      // A key the input method takes: its text arrives through TextCore.
      if (e.isComposing || e.keyCode === 229 || e.key === 'Process' || e.key === 'Dead') return;
      const name = keyName(e);
      if (!name) return;
      const m = modifiers(e);
      // Paste goes through the paste event, which is the only way to read the clipboard without a permission prompt.
      if ((m & 2) && name === 'V') return;
      const text = e.key.length === 1 && !(m & 2) ? e.key : null;
      app.Key(true, name, m, text);
      // Browser shortcuts stay the browser's (reload, developer tools, tab switching) unless they are editing keys.
      const browserOwned = (e.metaKey || e.ctrlKey) && !/^[ACXZY]$/.test(name) || /^F(5|11|12)$/.test(name);
      if (!browserOwned) e.preventDefault();
    });
    document.addEventListener('keyup', e => {
      const name = keyName(e);
      if (name && !e.isComposing) app.Key(false, name, modifiers(e), null);
    });
    document.addEventListener('paste', e => {
      app.Paste(e.clipboardData ? e.clipboardData.getData('text/plain') : '');
      e.preventDefault();
    });

    globalThis.addEventListener('focus', () => app.Active(true));
    globalThis.addEventListener('blur', () => app.Active(false));
    const dark = globalThis.matchMedia('(prefers-color-scheme: dark)');
    dark.addEventListener('change', () => app.Theme(dark.matches));
    app.Theme(dark.matches);
  });
}

// WPF copied text: only allowed while handling a key or a click, which is when WPF copies.
export function setClipboard(text) {
  if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(text).catch(() => {});
}
export function setStatus(text) { document.getElementById('status').textContent = text; }
export function baseUri() { return document.baseURI; }
export function query() { return globalThis.location.search; }
