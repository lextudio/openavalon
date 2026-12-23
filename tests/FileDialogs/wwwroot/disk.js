// Stands in for the user's computer: the browser's private file system for the disk, and pickers that answer by themselves. A
// real picker is the browser's own window, which a test cannot operate; the handles are of the same kind.
let disk, answer, refuse = false;
export let asked = '';

export async function format() {
  const root = await navigator.storage.getDirectory();
  await root.removeEntry('disk', { recursive: true }).catch(() => { });
  disk = await root.getDirectoryHandle('disk', { create: true });
  for (const kind of ['showOpenFilePicker', 'showSaveFilePicker', 'showDirectoryPicker']) {
    globalThis[kind] = async options => {
      asked = JSON.stringify(options, (key, value) => value instanceof FileSystemHandle ? value.name : value);
      if (refuse) { refuse = false; throw new DOMException('Must be handling a user gesture', 'SecurityError'); }
      if (answer === null) throw new DOMException('The user aborted a request.', 'AbortError');
      const handles = [];
      for (const path of answer.split('|')) handles.push(kind === 'showDirectoryPicker' ? await folder(path, true) : await file(path, kind === 'showSaveFilePicker'));
      return kind === 'showOpenFilePicker' ? handles : handles[0];
    };
  }
}

/** What the next picker answers; null cancels it. */
export function choose(paths) { answer = paths; }
/** The next picker wants a click first; the test gives it, on the button with this label. */
export function refuseOnce(label) { refuse = true; click(label); }
export const lastRequest = () => asked;

/** Clicks a button that OpenAvalon shows over the page, once it is there. */
export function click(label) {
  const timer = setInterval(() => {
    const button = [...document.querySelectorAll('dialog button, #openavalon-files button')].find(b => b.textContent === label);
    if (button) { clearInterval(timer); button.click(); }
  }, 50);
}

async function folder(path, create) {
  let at = disk;
  for (const part of path.split('/')) at = await at.getDirectoryHandle(part, { create });
  return at;
}
const file = async (path, create) => (path.includes('/') ? await folder(path.slice(0, path.lastIndexOf('/')), create) : disk)
  .getFileHandle(path.slice(path.lastIndexOf('/') + 1), { create });

export async function write(path, text) {
  const writer = await (await file(path, true)).createWritable();
  await writer.write(text);
  await writer.close();
}
/** The text of a file on the disk; null when there is none. */
export async function read(path) {
  try { return await (await (await file(path, false)).getFile()).text(); }
  catch (e) { if (e.name === 'NotFoundError') return null; throw e; }
}
export async function remove(path) { await (await folder(path.slice(0, path.lastIndexOf('/')), false)).removeEntry(path.slice(path.lastIndexOf('/') + 1)); }
/** What the browser does when the user comes back to the page. */
export function comeBack() { dispatchEvent(new Event('focus')); }
export const signs = () => document.getElementById('openavalon-files')?.textContent ?? '';
