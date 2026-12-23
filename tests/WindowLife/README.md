# WindowLife

Checks what happens to windows when others open over them and close, with one application for every platform:

- a window and its content are loaded once, stay loaded while a dialog or another window covers them or while they are
  hidden, and are unloaded once, when the window closes;
- the window below stays animated, also when `ShowDialog` is called from `CompositionTarget.Rendering`, an animation's
  `Completed` or `SizeChanged`;
- the window on top is active and its box has the focus; when it closes or hides, the window below is active again;
- a popup that stays open outlives a dialog;
- a window that says where it goes (`Left` and `Top`, or `ShowActivated="False"`) keeps its size, moves, and leaves the first
  window active below it;
- on a phone and in a browser, windows are in device-independent units and points of the screen in pixels, as on Windows.

It prints `WINDOWLIFE PASS ...` or `WINDOWLIFE FAIL ...` for each check, then `WINDOWLIFE ALL PASSED` or
`WINDOWLIFE <n> FAILED`. With `WINDOWLIFE_EXIT=1` it exits after that, with the number of failed checks.

## Running it

Build one head at a time with `-f`: `net10.0-desktop`, `net10.0-ios26.0`, `net10.0-android`, or `net11.0-browser` with
`-p:WindowLifeBrowser=true`. The output goes to the console, `simctl launch --console-pty`, `adb logcat -s DOTNET`, or the
browser's console. A browser stops its frames, and with them the checks, while the page is not visible.

On Wayland the compositor needs a keyboard, or no window ever gets the focus. In a headless session `wtype -s 80000 -k Shift_L &`
provides one.

## By hand

After the checks the page stays. Tap **Open dialog**, rotate the device or resize the browser window while the dialog is
open, type into the dialog, close it, and type into the main box. `TAP` lines report what was typed and how often the main
window was loaded, `SIZE` lines the sizes of the windows. A rotation has to reach both windows, also after a dialog was shown.

## Looking inside

`-p:DevFlowAgent=<folder>` builds the DevFlow agent into the app, on port 9355: it lists the elements, reads their
properties, taps, types and takes screenshots over HTTP, on the desktop, Android and iOS. The folder is the build output of
`LeXtudio.DevFlow.Agent.LibreWpf` in `lextudio/ui-labs`, whose `AGENTS.md` shows the requests. Without the property nothing of
it is in the app.
