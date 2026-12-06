// Canvas pointer events -> XsgBrowser.Program.Pointer (device pixels), and a frame callback.
export function install(selector) {
  const canvas = document.querySelector(selector);
  const exportsPromise = globalThis.getDotnetRuntime(0).getAssemblyExports('XsgBrowser.dll');
  exportsPromise.then(exports => {
    const pointer = exports.XsgBrowser.Program.Pointer;
    const send = (kind, e) => {
      const r = canvas.getBoundingClientRect();
      const s = globalThis.devicePixelRatio || 1;
      pointer(kind, (e.clientX - r.left) * s, (e.clientY - r.top) * s);
    };
    canvas.addEventListener('pointerdown', e => { canvas.setPointerCapture(e.pointerId); send(0, e); });
    canvas.addEventListener('pointermove', e => send(1, e));
    canvas.addEventListener('pointerup', e => send(2, e));
    canvas.addEventListener('pointerleave', e => send(3, e));
  });
}
export function setStatus(text) { document.getElementById('status').textContent = text; }
export function baseUri() { return document.baseURI; }
