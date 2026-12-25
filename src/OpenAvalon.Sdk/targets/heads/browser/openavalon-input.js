// Browser input -> LibreWPF.Hosting.LibreWpfBrowserEntry (coordinates in device pixels), the browser entry point
// OpenAvalon.Sdk compiles into a -browser head (targets/heads/OpenAvalon.Entry.Browser.cs). Copied from the XsgApp sample.
// Mouse, wheel, keys and paste. The keyboard focus is on the hidden textarea that TextCore adds to the page
// (targets/heads/OpenAvalon.BrowserTextInput.cs), which takes the input method and text without a key; key and paste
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
  NumLock: 'NumLock', ScrollLock: 'Scroll', Pause: 'Pause',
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

// A phone's browser shows its keyboard only for a focus given while a finger lifts. TextCore's textarea took the focus
// from script, so a tap on a text box gives it again (blur first: focusing the focused element shows nothing); a tap
// elsewhere hides the keyboard. Active(true) tells the text input it has the focus back.
function touchKeyboard(app, x, y) {
  const area = document.querySelector('textarea[data-textcore]');
  if (!area) return;
  if (app.IsEditableAt(x, y)) {
    area.blur();
    area.focus({ preventScroll: true });
    app.Active(true);
  } else if (document.activeElement === area) {
    area.blur();
  }
}

export function install(selector, assembly) {
  const canvas = document.querySelector(selector);
  globalThis.getDotnetRuntime(0).getAssemblyExports(assembly).then(exports => {
    const app = exports.LibreWPF.Hosting.LibreWpfBrowserEntry;
    const at = e => {
      const r = canvas.getBoundingClientRect();
      const s = globalThis.devicePixelRatio || 1;
      return [(e.clientX - r.left) * s, (e.clientY - r.top) * s];
    };
    // Mouse buttons: 1 left, 2 right, 3 middle.
    const button = e => e.button === 2 ? 2 : e.button === 1 ? 3 : 1;
    const isMouse = e => e.pointerType === 'mouse';

    canvas.addEventListener('pointerdown', e => {
      // A pointer the browser no longer tracks (or a synthetic one) cannot be captured; its events still count.
      try { canvas.setPointerCapture(e.pointerId); } catch { }
      const [x, y] = at(e);
      if (isMouse(e)) app.Mouse(1, x, y, button(e), modifiers(e)); else app.Pointer(0, e.pointerId, x, y, e.isPrimary);
      e.preventDefault();
    });
    canvas.addEventListener('pointermove', e => {
      const [x, y] = at(e);
      if (isMouse(e)) app.Mouse(0, x, y, 0, modifiers(e)); else if (e.buttons) app.Pointer(1, e.pointerId, x, y, e.isPrimary);
    });
    canvas.addEventListener('pointerup', e => {
      const [x, y] = at(e);
      if (isMouse(e)) app.Mouse(2, x, y, button(e), modifiers(e)); else app.Pointer(2, e.pointerId, x, y, e.isPrimary);
      if (!isMouse(e) && e.isPrimary) touchKeyboard(app, x, y);
    });
    canvas.addEventListener('pointercancel', e => { const [x, y] = at(e); app.Pointer(3, e.pointerId, x, y, e.isPrimary); });
    canvas.addEventListener('pointerleave', e => { if (isMouse(e)) app.Mouse(3, 0, 0, 0, 0); });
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
      if ((m & 2) && name === 'V' || m === 1 && name === 'Insert') return;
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
    document.addEventListener('paste', async e => {
      e.preventDefault();
      const data = e.clipboardData;
      // The event's data is gone after the first await.
      const text = data ? data.getData('text/plain') : '', html = data ? data.getData('text/html') : '';
      const picture = data && [...data.files].find(file => file.type === 'image/png');
      app.Paste(text, html, picture ? new Uint8Array(await picture.arrayBuffer()) : new Uint8Array());
    });

    globalThis.addEventListener('focus', () => app.Active(true));
    globalThis.addEventListener('blur', () => app.Active(false));
    // A phone's on-screen keyboard leaves the page its size and shrinks only the visual viewport; what it covers is
    // reported to the host, which lays the window out above it and keeps the focused box in view.
    const viewport = globalThis.visualViewport;
    if (viewport) {
      const report = () => app.InputPane(Math.max(0, globalThis.innerHeight - viewport.height - viewport.offsetTop));
      viewport.addEventListener('resize', report);
      viewport.addEventListener('scroll', report);
    }
    const dark = globalThis.matchMedia('(prefers-color-scheme: dark)');
    dark.addEventListener('change', () => app.Theme(dark.matches));
    app.Theme(dark.matches);
  });
}

// WPF copied: only allowed while handling a key or a click, which is when WPF copies.
export function setClipboard(text, html, png) {
  const clipboard = navigator.clipboard;
  if (!clipboard) return;
  if (html === null && png === null || !clipboard.write || !globalThis.ClipboardItem) {
    if (clipboard.writeText) clipboard.writeText(text ?? '').catch(() => {});
    return;
  }
  const types = {};
  if (text !== null) types['text/plain'] = new Blob([text], { type: 'text/plain' });
  if (html !== null) types['text/html'] = new Blob([html], { type: 'text/html' });
  if (png !== null) types['image/png'] = new Blob([new Uint8Array(png)], { type: 'image/png' });
  clipboard.write([new ClipboardItem(types)]).catch(() => {});
}
// The clipboard without a paste event, for a menu's Paste. The browser may ask the user; null when it refuses.
export async function readClipboard() {
  try {
    const clipboard = navigator.clipboard;
    const result = { text: '', html: '', png: new Uint8Array() };
    if (!clipboard.read) {
      result.text = await clipboard.readText();
      return result;
    }
    for (const item of await clipboard.read()) {
      const read = async type => item.types.includes(type) ? await item.getType(type) : null;
      const text = await read('text/plain'), html = await read('text/html'), png = await read('image/png');
      if (text) result.text ||= await text.text();
      if (html) result.html ||= await html.text();
      if (png) result.png = new Uint8Array(await png.arrayBuffer());
    }
    return result;
  } catch { return null; }
}
// WPF's cursor, by the name of its Cursors member, as the canvas's CSS cursor.
const cursors = {
  Arrow: 'default', IBeam: 'text', Hand: 'pointer', Cross: 'crosshair', Wait: 'wait', AppStarting: 'progress',
  No: 'not-allowed', Help: 'help', SizeAll: 'move', SizeWE: 'ew-resize', SizeNS: 'ns-resize', SizeNWSE: 'nwse-resize',
  SizeNESW: 'nesw-resize', UpArrow: 'default', None: 'none', ScrollAll: 'all-scroll', ScrollWE: 'ew-resize',
  ScrollNS: 'ns-resize', Pen: 'crosshair',
};
export function setCursor(name) {
  const canvas = document.getElementById('progpu-canvas');
  if (canvas) canvas.style.cursor = cursors[name] || 'default';
}
export function loaded() { document.getElementById('loading')?.remove(); }
export function setStatus(text) { document.getElementById('status').textContent = text; }
export function baseUri() { return document.baseURI; }
export function query() { return globalThis.location.search; }
