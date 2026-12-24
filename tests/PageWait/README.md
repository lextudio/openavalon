# Waits of a page

`ShowDialog`, `MessageBox.Show` and `Dispatcher.PushFrame` wait in a page by suspending WebAssembly
(`src/OpenAvalon.Sdk/targets/heads/browser/openavalon_wait.c` and `openavalon-dialogs.js`). The runtime has one stack in linear memory, so
waiting calls must go on in the reverse order they stopped in. This test breaks that rule if the script lets it: several calls enter the
runtime from promises, and each runs a random program of nested calls that wait, throw, catch and allocate. It runs in Node.js, without a
page and without WPF.

```bash
tests/PageWait/test.sh                      # the script of this checkout
tests/PageWait/test.sh <openavalon-dialogs.js>   # another version of it
```

It needs .NET SDK 11 with the `wasm-tools` workload, whose Node.js it uses (`DOTNET=<path>` names another `dotnet`). The seeds are fixed. The
last line is `PAGEWAIT PASS ...`; overwritten memory shows as an assertion of the runtime, "memory access out of bounds" or no end within
60 seconds. The version of the script in OpenAvalon 12.0.0-preview.213 and earlier fails.

Before that the program sets `Thread.Priority`, on which .NET's page runtime ends the program; `openavalon_threads.c` prevents it.

The publish workflow runs it in the job that builds ProGPU's engine for WebAssembly.

Two calls cannot wait: one inside a JavaScript function that .NET called, and the callback of a `System.Threading.Timer`. The page host
asks `openavalon_cannot_wait` first and throws an `InvalidOperationException`; the test checks the answers.
