// OpenFileDialog, SaveFileDialog and OpenFolderDialog in a page: the browser's own pickers (File System Access, in Chrome and
// Edge). A page gets handles, not paths, and a WPF application expects a path. It gets the path of a copy in the page's file
// system: /files/<n>/<name> for a file, /folders/<name> for a folder. What the application writes there goes to the computer
// about a second later; what changes on the computer comes back when the page gets the focus.
// Only files travel: a new folder is on the computer once there is a file in it.
// The files are the user's own: nothing on the computer is replaced or deleted that this page has not seen in its present state.
//
// A page with folders of its own sets globalThis.openAvalonFolders = { pick(), find(handle) } before the application starts:
// pick() is called from the user's click and gives the path of the folder it brought in, or null; find gives the path of a
// file that is in one of its folders already, or null.
const mostFiles = 20000, mostBytes = 2 ** 30, mostDeleted = 10;
const pickers = { OpenFile: 'showOpenFilePicker', SaveFile: 'showSaveFilePicker', PickFolder: 'showDirectoryPicker' };

// { root, name, handle, path, known, looks }: path is the file's, null for a folder. known: what is the same here and on the
// computer, by path: { here, disk } (stamps); looks: how a changed file looked half a second ago.
const mounts = [];
const conflicts = new Map(); // path -> mount

const files = () => globalThis.getDotnetRuntime(0).Module.FS;
const node = path => { try { return files().lookupPath(path).node; } catch { return null; } };
const stamp = n => `${+(n.mtime ?? n.timestamp)} ${n.usedBytes}`;
const diskStamp = file => `${file.lastModified} ${file.size}`;
const parent = path => path.slice(0, path.lastIndexOf('/'));
const leaf = path => path.slice(path.lastIndexOf('/') + 1);
const same = (a, b) => a.length === b.length && a.every((value, i) => value === b[i]);
const read = async file => new Uint8Array(await file.arrayBuffer());

// ---- The dialogs ----

/** Why there is no dialog of this kind; empty when there is one. */
export function whyNot(kind) {
  if (kind === 'PickFolder' && globalThis.openAvalonFolders) return '';
  return pickers[kind] in globalThis ? '' : 'This browser has no file pickers for pages (File System Access). Chrome and Edge on a computer have them, on https and localhost.';
}

/**
 * Shows a dialog and gives the chosen paths, separated by NUL; empty when the user has cancelled. Called straight from the
 * user's click or key, which the browser asks for. filters: a line for each, the description, a tab, the extensions.
 */
export async function pick(kind, title, name, filters, multiple, folder) {
  if (kind === 'PickFolder' && globalThis.openAvalonFolders) return await globalThis.openAvalonFolders.pick() ?? '';
  const options = { id: 'openavalon' };
  const start = mounts.find(m => m.path === null && (folder + '/').startsWith(m.root + '/'));
  if (start) options.startIn = start.handle;
  if (kind === 'PickFolder') options.mode = 'readwrite';
  else {
    const types = filters.split('\n').map(line => line.split('\t')).map(([description, extensions]) => ({
      description, accept: { 'application/x-openavalon': (extensions ?? '').split(' ').filter(e => /^\.[A-Za-z0-9+.]{0,14}[A-Za-z0-9+]$/.test(e)) }
    })).filter(type => type.accept['application/x-openavalon'].length > 0);
    if (types.length > 0) options.types = types;
    if (kind === 'SaveFile') options.suggestedName = name; else options.multiple = multiple;
  }
  const show = async () => [await globalThis[pickers[kind]](options)].flat();
  try {
    let handles;
    try { handles = await show(); }
    catch (e) {
      // The click was too long ago, or there was none.
      if (e.name !== 'SecurityError' && e.name !== 'NotAllowedError') throw e;
      handles = await askForClick(title || { OpenFile: 'Open a file', SaveFile: 'Save a file', PickFolder: 'Open a folder' }[kind], show);
    }
    const paths = [];
    for (const handle of handles) paths.push(await (handle.kind === 'directory' ? openFolder(handle) : openFile(handle, kind === 'SaveFile')));
    return paths.join('\0');
  }
  catch (e) {
    if (e.name === 'AbortError') return '';
    throw e;
  }
  finally { cover(); }
}

// An element over the page that keeps its input: what has to be answered before the application goes on.
let covering = null;
function cover(text, ...buttons) {
  if (!text) { covering?.close(); covering?.remove(); covering = null; return null; }
  if (!covering) {
    covering = document.createElement('dialog');
    covering.style.cssText = 'font:14px system-ui,sans-serif;border:1px solid #888;border-radius:6px;padding:16px';
    // The page's own handlers (openavalon-input.js) send every key to WPF.
    for (const type of ['keydown', 'keyup', 'paste', 'pointerdown', 'pointerup', 'wheel']) covering.addEventListener(type, e => e.stopPropagation());
    covering.addEventListener('cancel', e => e.preventDefault());
    document.body.append(covering);
    covering.showModal();
  }
  fill(covering, text, buttons);
  return covering;
}

function fill(element, text, buttons) {
  element.replaceChildren(text);
  for (const [label, act] of buttons) {
    const button = document.createElement('button');
    button.textContent = label;
    button.style.marginLeft = '10px';
    button.onclick = act;
    element.append(button);
  }
}

const askForClick = (title, show) => new Promise((resolve, reject) => {
  const cancel = () => reject(new DOMException('Cancelled', 'AbortError'));
  const dialog = cover(title, ['Choose…', () => show().then(resolve, reject)], ['Cancel', cancel]);
  dialog.oncancel = cancel;
  dialog.querySelector('button').focus();
});

// A line at the top of the page, one for each subject, that leaves the application alone.
function sign(id, text, ...buttons) {
  id = 'openavalon-files-' + id;
  document.getElementById(id)?.remove();
  if (!text) return;
  let stack = document.getElementById('openavalon-files');
  if (!stack) {
    stack = document.createElement('div');
    stack.id = 'openavalon-files';
    stack.style.cssText = 'position:fixed;left:50%;top:4px;transform:translateX(-50%);z-index:20;font:13px system-ui,sans-serif;color:#222';
    document.body.append(stack);
  }
  const line = document.createElement('div');
  line.id = id;
  line.style.cssText = 'margin:2px;padding:6px 10px;background:#fff3cd;border:1px solid #b58900;border-radius:4px';
  fill(line, text, buttons);
  stack.append(line);
}

// ---- From the computer into the page ----

let count = 0;
async function openFile(handle, isSave) {
  for (const mount of mounts) {
    if (mount.path !== null) { if (await mount.handle.isSameEntry(handle)) { await receive(mount); return mount.path; } }
    else {
      const parts = await mount.handle.resolve(handle);
      if (parts) { await receive(mount); return [mount.root, ...parts].join('/'); }
    }
  }
  const other = await globalThis.openAvalonFolders?.find?.(handle);
  if (other) return other;
  const root = `/files/${++count}`, path = `${root}/${handle.name}`;
  const mount = { root, name: handle.name, handle, path, known: new Map(), looks: new Map() };
  files().mkdirTree(root);
  const file = await handle.getFile();
  // The picker has made a new file already; for the application there is none until it writes one.
  if (isSave && file.size === 0) mount.known.set(path, { here: '', disk: diskStamp(file) });
  else put(mount, path, file, await read(file));
  add(mount);
  return path;
}

async function openFolder(handle) {
  for (const mount of mounts) if (mount.path === null && await mount.handle.isSameEntry(handle)) { await receive(mount); return mount.root; }
  let root = `/folders/${handle.name}`;
  for (let n = 2; node(root); n++) root = `/folders/${handle.name}-${n}`;
  const mount = { root, name: handle.name, handle, path: null, known: new Map(), looks: new Map() };
  cover(`Reading ${handle.name}…`);
  const found = await list(mount, () => true, (done, all) => cover(`Reading ${handle.name}: ${done} of ${all} files`));
  // Nothing of it is in the page when a file cannot be read or there are too many.
  files().mkdirTree(root);
  for (const folder of found.folders) files().mkdirTree(folder);
  for (const f of found.files) put(mount, f.path, f.file, f.bytes);
  add(mount);
  return root;
}

let timer = 0;
function add(mount) {
  mounts.push(mount);
  if (timer) return;
  timer = setInterval(() => round(false), 500);
  addEventListener('focus', () => round(true));
  addEventListener('beforeunload', e => { if (unsent()) e.preventDefault(); });
}

function put(mount, path, file, bytes) {
  const FS = files();
  FS.mkdirTree(parent(path));
  FS.writeFile(path, bytes);
  FS.utime(path, file.lastModified, file.lastModified);
  mount.known.set(path, { here: stamp(node(path)), disk: diskStamp(file) });
}

/** The files on the computer, with the bytes of those that wanted(path, file) says yes to. */
async function list(mount, wanted, progress) {
  const all = [], folders = [];
  if (mount.path !== null) all.push({ path: mount.path, handle: mount.handle });
  else {
    const into = async (folder, path) => {
      for await (const entry of folder.values()) {
        const at = `${path}/${entry.name}`;
        if (entry.kind === 'directory') { folders.push(at); await into(entry, at); }
        else if (all.push({ path: at, handle: entry }) > mostFiles) throw new Error(`${mount.name} has more than ${mostFiles} files. Choose a smaller folder.`);
      }
    };
    await into(mount.handle, mount.root);
  }
  let next = 0, bytes = 0, told = performance.now();
  const work = async () => {
    while (next < all.length) {
      const f = all[next++];
      try {
        f.file = await f.handle.getFile();
        if (!wanted(f.path, f.file)) continue;
        if ((bytes += f.file.size) > mostBytes) throw new Error(`${mount.name} has more than 1 GB of files. Choose a smaller folder.`);
        f.bytes = await read(f.file);
      } catch (e) {
        if (e.name !== 'NotFoundError') throw e; // else gone meanwhile
        f.file = null;
      }
      if (progress && performance.now() - told > 200) { told = performance.now(); progress(next, all.length); }
    }
  };
  await Promise.all(Array.from({ length: 32 }, work));
  return { files: all.filter(f => f.file), folders };
}

/** Takes what has changed on the computer, unless it has changed here too. */
async function receive(mount) {
  const found = await list(mount, (path, file) => mount.known.get(path)?.disk !== diskStamp(file));
  const seen = new Set();
  for (const { path, file, bytes } of found.files) {
    seen.add(path);
    if (!bytes || conflicts.has(path)) continue;
    const here = node(path), known = mount.known.get(path);
    if (here ? stamp(here) === known?.here : !known || (known.here === '' && file.size > 0)) put(mount, path, file, bytes);
    else if (here && same(files().readFile(path), bytes)) mount.known.set(path, { here: stamp(here), disk: diskStamp(file) });
    else if (here) conflicts.set(path, mount);
    // Else deleted here just now: send decides.
  }
  for (const [path, known] of [...mount.known]) {
    if (seen.has(path) || conflicts.has(path)) continue;
    mount.known.delete(path); // what has changed here is written again
    const here = node(path);
    if (here && stamp(here) === known.here) files().unlink(path);
  }
}

// ---- From the page to the computer ----

/** What the computer does not have yet: { changed: [path], gone: [path] }. */
function pending(mount) {
  const changed = [], FS = files();
  if (mount.path !== null) {
    if (!node(mount.path)) {
      // WPF adds an extension to a name that was chosen without one: the application writes the file under that name.
      const longer = Object.keys(node(mount.root)?.contents ?? {}).find(name => name.startsWith(leaf(mount.path) + '.'));
      if (!longer) return { changed, gone: [] };
      const known = mount.known.get(mount.path);
      mount.known.delete(mount.path);
      mount.path = `${mount.root}/${longer}`;
      if (known) mount.known.set(mount.path, { here: '', disk: known.disk });
    }
    if (stamp(node(mount.path)) !== mount.known.get(mount.path)?.here && !conflicts.has(mount.path)) changed.push(mount.path);
    return { changed, gone: [] };
  }
  const seen = new Set();
  const into = (folder, path) => {
    for (const [name, child] of Object.entries(folder.contents)) {
      const at = `${path}/${name}`;
      if (FS.isDir(child.mode)) into(child, at);
      else if (FS.isFile(child.mode)) {
        seen.add(at);
        if (stamp(child) !== mount.known.get(at)?.here && !conflicts.has(at)) changed.push(at);
      }
    }
  };
  const top = node(mount.root);
  if (!top) return { changed, gone: [] }; // the application has removed the copy itself
  into(top, mount.root);
  return { changed, gone: [...mount.known.keys()].filter(path => !seen.has(path) && !conflicts.has(path)) };
}

const unsent = () => conflicts.size > 0 || mounts.some(mount => { const { changed, gone } = pending(mount); return changed.length + gone.length > 0; });

async function folderOf(mount, path, create) {
  let folder = mount.handle;
  for (const part of path.slice(mount.root.length + 1).split('/').slice(0, -1)) folder = await folder.getDirectoryHandle(part, { create });
  return folder;
}

async function onDisk(mount, path) {
  try {
    const handle = mount.path !== null ? mount.handle : await (await folderOf(mount, path, false)).getFileHandle(leaf(path));
    return { handle, file: await handle.getFile() };
  } catch (e) {
    if (e.name === 'NotFoundError') return null;
    throw e;
  }
}

/** Whether the page may write. The browser asks the user, once, and only right after a click or a key. */
async function mayWrite(mount) {
  const mode = { mode: 'readwrite' };
  if (await mount.handle.queryPermission(mode) === 'granted') return true;
  if (!mount.asked && navigator.userActivation?.isActive) {
    mount.asked = true;
    if (await mount.handle.requestPermission(mode) === 'granted') return true;
  }
  if (!mount.signed) {
    mount.signed = true;
    sign('write' + mounts.indexOf(mount), `${mount.name} has changes that are not on this computer yet.`, ['Save', async () => {
      if (await mount.handle.requestPermission(mode) !== 'granted') return;
      mount.signed = false;
      sign('write' + mounts.indexOf(mount));
    }]);
  }
  return false;
}

async function send(mount) {
  let { changed, gone } = pending(mount);
  // A file that is being written looks different each time: only one that has kept still is complete.
  const looks = new Map(changed.map(path => [path, stamp(node(path))]));
  changed = changed.filter(path => mount.looks.get(path) === looks.get(path));
  mount.looks = looks;
  if (changed.length + gone.length === 0 || !await mayWrite(mount)) return;

  for (const path of changed) {
    const here = looks.get(path), there = await onDisk(mount, path);
    const n = node(path);
    if (!n || stamp(n) !== here) continue; // changed again: next time
    const bytes = files().readFile(path).slice();
    if (there && diskStamp(there.file) !== mount.known.get(path)?.disk) {
      if (same(await read(there.file), bytes)) mount.known.set(path, { here, disk: diskStamp(there.file) });
      else conflicts.set(path, mount);
      continue;
    }
    const handle = there?.handle ?? (mount.path !== null ? mount.handle : await (await folderOf(mount, path, true)).getFileHandle(leaf(path), { create: true }));
    const writer = await handle.createWritable(); // a file beside it, which takes its place when closed
    try { await writer.write(bytes); await writer.close(); }
    catch (e) { await writer.abort().catch(() => { }); throw e; }
    mount.known.set(path, { here, disk: diskStamp(await handle.getFile()) });
  }

  if (gone.length > mostDeleted && !mount.mayDelete) {
    if (mount.deleting === gone.length) return;
    mount.deleting = gone.length;
    const answer = act => () => { sign('delete'); mount.deleting = 0; act(); };
    return sign('delete', `${gone.length} files of ${mount.name} were deleted here. Delete them on this computer too?`,
      ['Delete', answer(() => { mount.mayDelete = true; })],
      ['Bring them back', answer(() => { for (const path of gone) if (!node(path)) mount.known.delete(path); round(true); })]);
  }
  if (mount.deleting) { mount.deleting = 0; sign('delete'); }
  mount.mayDelete = false;
  for (const path of gone) {
    if (node(path)) continue;
    const there = await onDisk(mount, path), known = mount.known.get(path);
    mount.known.delete(path);
    if (!there || diskStamp(there.file) !== known.disk) continue; // changed outside: it comes back
    await (await folderOf(mount, path, false)).removeEntry(leaf(path));
    // Folders that are gone here and are empty there now.
    for (let up = parent(path); up !== mount.root && !node(up); up = parent(up)) {
      try { await (await folderOf(mount, up, false)).removeEntry(leaf(up)); } catch { break; }
    }
  }
}

let busy = false, look = false, asking = '';
async function round(wantsLook) {
  look ||= wantsLook;
  if (busy) return;
  busy = true;
  const looks = look;
  look = false;
  for (const [i, mount] of mounts.entries()) {
    try {
      await send(mount);
      if (looks) await receive(mount);
      if (mount.failed) { mount.failed = false; sign('failed' + i); }
    } catch (e) {
      // The disk or the permission is away. Nothing is deleted, and the next round tries again.
      if (!mount.failed) { mount.failed = true; console.error(`[OpenAvalon] ${mount.name}:`, e); sign('failed' + i, `${mount.name} cannot be saved on this computer: ${e.message}`); }
    }
  }
  askAboutConflicts();
  busy = false;
}

function askAboutConflicts() {
  const names = [...conflicts.keys()];
  if (names.join('\0') === asking) return;
  asking = names.join('\0');
  if (names.length === 0) return sign('conflict');
  const settle = async mine => {
    for (const [path, mount] of [...conflicts]) {
      const there = await onDisk(mount, path);
      if (!there) mount.known.delete(path);
      else if (mine) mount.known.set(path, { here: '', disk: diskStamp(there.file) }); // the next round writes it
      else put(mount, path, there.file, await read(there.file));
      conflicts.delete(path);
    }
    askAboutConflicts();
  };
  const more = names.length > 3 ? ` and ${names.length - 3} more` : '';
  sign('conflict', `Changed here and on this computer: ${names.slice(0, 3).map(leaf).join(', ')}${more}. The file on this computer was left alone.`,
    ['Keep mine', () => settle(true)], ['Take the other one', () => settle(false)]);
}
