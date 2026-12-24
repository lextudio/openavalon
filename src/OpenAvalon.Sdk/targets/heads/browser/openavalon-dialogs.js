// Lets managed code wait for the next frame without returning to the browser (JavaScript Promise Integration, in Chrome and
// Edge from version 137), so that Window.ShowDialog and MessageBox.Show block in a page as on the desktop. index.html loads it
// before main.js: it wraps the .NET runtime's exports and one import (openavalon_wait.c) while the runtime is instantiated.
//
// The runtime does not know about it, and it has one stack in linear memory. Two rules keep that stack intact:
// - while a call waits, nothing may move the stack pointer above the waiting call's frames;
// - waiting calls go on in the reverse order they stopped in (a dialog over a dialog ends first).
// A call goes on in a microtask after its promise is resolved. A microtask that was queued earlier could enter the runtime before
// that and wait too, above the call that then goes on. So the promise is only resolved in a task of its own, where none is queued.
// Breaking the rule overwrites the runtime's memory (tests/PageWait).
const supported = typeof WebAssembly.Suspending === 'function' && typeof WebAssembly.promising === 'function';
const waiting = [];   // { sp, ready, resume }, the innermost last
let runtime = null;   // the runtime's own exports

/** Why a call cannot wait here; empty when it can. */
export function whyNot() {
  if (!supported) return 'This browser cannot suspend WebAssembly (JavaScript Promise Integration). Chrome and Edge can, from version 137.';
  if (!runtime) return 'The page does not load openavalon-dialogs.js: wwwroot/index.html needs <script type="module" src="openavalon-dialogs.js"></script> before main.js.';
  return '';
}

// Exports that can lead to managed code which opens a dialog. Their callers use no return value.
const entries = ['mono_wasm_invoke_jsexport', 'mono_background_exec'];
const wait = 'openavalon_wait_for_frame_js';

// Calls that cannot wait. WebAssembly cannot suspend the frames of a JavaScript function that .NET called; the function would go on, and
// .NET's calls above it would overwrite the waiting one. The runtime ends the program when a timer is due while another's callback waits.
const cannotWait = 'openavalon_cannot_wait_js';
const callsJavaScript = /^SystemInteropJS_/;
let inJavaScript = 0, inTimer = 0;

const waitForFrame = () => new Promise(resolve => {
  const call = { sp: runtime.emscripten_stack_get_current(), ready: false };
  call.resume = () => { waiting.pop(); runtime._emscripten_stack_restore(call.sp); resolve(); };
  waiting.push(call);
  requestAnimationFrame(() => { call.ready = true; resumeInnermost(); });
});

const nextTask = new MessageChannel();
nextTask.port1.onmessage = resumeInnermost;

// In a task of its own: an animation frame or a message.
function resumeInnermost() {
  const call = waiting.at(-1);
  if (call?.ready) { call.ready = false; call.resume(); }
}

function wrapExports(real) {
  const all = { ...real };
  runtime = real;
  // The JavaScript caller of a call that now waits puts the stack pointer back to where it was before the call.
  all._emscripten_stack_restore = sp => real._emscripten_stack_restore(waiting.length ? Math.min(sp, waiting.at(-1).sp) : sp);
  for (const name of entries) {
    const enter = WebAssembly.promising(real[name]);
    all[name] = (...args) => {
      enter(...args).then(() => { if (waiting.length) nextTask.port2.postMessage(null); }, error => console.error(`[OpenAvalon] ${name}: ${error?.stack || error}`));
    };
    Object.defineProperty(all[name], 'length', { value: real[name].length }); // the runtime checks it
  }
  all.mono_wasm_execute_timer = () => {
    inTimer++;
    try { real.mono_wasm_execute_timer(); } finally { inTimer--; }
  };
  return all;
}

const countCalls = call => (...args) => {
  inJavaScript++;
  try { return call(...args); } finally { inJavaScript--; }
};

function wrapMembers(members) {
  const all = { ...members, [wait]: new WebAssembly.Suspending(waitForFrame), [cannotWait]: () => inJavaScript ? 1 : inTimer ? 2 : 0 };
  for (const name in members) if (callsJavaScript.test(name)) all[name] = countCalls(members[name]);
  return all;
}

if (supported) {
  const { instantiate, instantiateStreaming } = WebAssembly;
  // Only the .NET runtime imports the function; any other module on the page is left alone.
  const isRuntime = imports => Object.values(imports ?? {}).some(members => wait in members);
  const wrapImports = imports => Object.fromEntries(Object.entries(imports).map(([module, members]) =>
    [module, wait in members ? wrapMembers(members) : members]));
  const wrapInstance = instance => {
    const exports = wrapExports(instance.exports);
    WebAssembly.instantiate = instantiate;
    WebAssembly.instantiateStreaming = instantiateStreaming;
    return new Proxy(instance, { get: (target, key) => key === 'exports' ? exports : target[key] });
  };
  WebAssembly.instantiate = async (source, imports, ...rest) => {
    if (!isRuntime(imports)) return instantiate.call(WebAssembly, source, imports, ...rest);
    const result = await instantiate.call(WebAssembly, source, wrapImports(imports), ...rest);
    return result instanceof WebAssembly.Instance ? wrapInstance(result) : { module: result.module, instance: wrapInstance(result.instance) };
  };
  WebAssembly.instantiateStreaming = async (source, imports, ...rest) => {
    if (!isRuntime(imports)) return instantiateStreaming.call(WebAssembly, source, imports, ...rest);
    const result = await instantiateStreaming.call(WebAssembly, source, wrapImports(imports), ...rest);
    return { module: result.module, instance: wrapInstance(result.instance) };
  };
}
