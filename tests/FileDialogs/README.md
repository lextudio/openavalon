# FileDialogs

Opens `OpenFileDialog`, `SaveFileDialog` and `OpenFolderDialog` in a page, uses what they give as any WPF application does, and
checks what is on the disk: names and filters, writing back, changes on the disk, a file that changed on both sides, files of a
folder that is open, new, changed and deleted files of a folder, and the question before many files are deleted.

`wwwroot/disk.js` stands in for the computer: the browser's private file system, and pickers that answer by themselves. A real
picker is a window of the browser, which a test cannot operate.

```bash
dotnet run --project tests/FileDialogs    # then open the address in Chrome or Edge, and keep the page visible
```

It writes `FILEDIALOGS PASS ...` or `FILEDIALOGS FAIL ...` for each check to the browser's console, then
`FILEDIALOGS ALL PASSED` or `FILEDIALOGS <n> FAILED`, after about a minute.
