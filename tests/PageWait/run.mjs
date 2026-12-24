// node --experimental-wasm-jspi run.mjs <published wwwroot> <openavalon-dialogs.js> <first seed> <programs>
import { pathToFileURL } from 'node:url';
const [site, dialogs, ...args] = process.argv.slice(2);
globalThis.requestAnimationFrame = callback => setTimeout(callback, 1);
globalThis.nextTurn = async microtasks => { while (microtasks-- > 0) await null; };
globalThis.callNow = action => action();
setTimeout(() => { console.log('PAGEWAIT FAIL no end after 60 s'); process.exit(1); }, 60000);
await import(pathToFileURL(dialogs)); // before the runtime, as in index.html
const { dotnet } = await import(pathToFileURL(`${site}/_framework/dotnet.js`));
const { runMain } = await dotnet.withApplicationArguments(...args).create();
process.exit(await runMain('PageWait', args));
