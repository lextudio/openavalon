# Frame pacing: a local check

Run it on a Mac after a change to `WpfFramePacer`, `DisplayFrameClock`, `MacDisplayLink`, the window's loop in `ProGpuWpfWindowHost`, WPF's
animation timing (`MediaContext`), or `Window.ShowDialog`. It takes about a minute and shows its windows meanwhile. The screen must be unlocked. After a change to
`WaylandFrameClock`, `WaylandWindow` or `WaylandConnection`, run it on Linux too (below).

It builds with `OpenAvalon.Sdk` from the local feed (`src/OpenAvalon.Packages`):

```bash
dotnet build tests/FramePacing -c Release
```

Then run `tests/FramePacing/bin/Release/net10.0/FramePacing.dll` on the .NET 10 runtime. After packing the feed again, first remove the old
`openavalon.*` packages of this version from the NuGet packages folder of the build, or it uses those.

It prints a line for each check, and its exit code is the number of failures:

- On every display, an animated window draws once for each refresh: at least 80% of the rate that Core Graphics gives (65% on Linux), and never
  twice in one refresh. The refreshes must come from the display and not from a timer.
- A window at rest draws nothing while another one is animated.
- An animation goes on under a modal dialog.
- The same, and all dispatcher work still runs (every priority, a timer, another thread), wherever the dialog was opened
  (`Dialogs.cs`): dispatcher operations of four priorities, a timer, `CompositionTarget.Rendering`, an animation's `Completed`,
  `SizeChanged` during layout, another thread, and a dialog. Stock WPF keeps the window animated in the cases measured on Windows
  (an `Input` operation, `Rendering`, `Completed`, `SizeChanged`).
- An open popup does not stop the window below it.
- Nothing is drawn after the animation has ended.

## Linux (Wayland)

`linux.sh` starts a sway without a screen for each rate and runs the check in it:

```bash
tests/FramePacing/linux.sh <path of FramePacing.dll> [hertz...]
```

The rates are 120, 60 and 30 when none is given. The machine or container needs sway, a Vulkan driver such as lavapipe, and `dotnet`. The rate
comes from the script (`FRAMEPACING_HERTZ`), so that OpenAvalon is not asked about itself. The limit is lower than on a Mac because a software
renderer loses more refreshes: in six runs at 120 Hz it drew 88 to 111 frames per second.

## When it fails

A busy machine loses refreshes, so look at the load (`uptime`) before blaming the code. A display of 60 Hz or less cannot tell the timer from
the display by the rate alone; the first check of each display does. The DevFlow Inspector's Rendering tab shows the same events for any
application (`doc/rendering-inspector-design.md`, section 5).
