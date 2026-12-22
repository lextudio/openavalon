# Frame pacing: a local check

Run it on a Mac after a change to `WpfFramePacer`, `DisplayFrameClock`, `MacDisplayLink`, the window's loop in `ProGpuWpfWindowHost`, or
WPF's animation timing. It takes half a minute and shows its windows meanwhile. The screen must be unlocked.

It builds with `OpenAvalon.Sdk` from the local feed (`src/OpenAvalon.Packages`):

```bash
dotnet build tests/FramePacing -c Release
```

Then run `tests/FramePacing/bin/Release/net10.0/FramePacing.dll` on the .NET 10 runtime. After packing the feed again, first remove the old
`openavalon.*` packages of this version from the NuGet packages folder of the build, or it uses those.

It prints a line for each check, and its exit code is the number of failures:

- On every display, an animated window draws once for each refresh: at least 80% of the rate that Core Graphics gives, and never twice in one
  refresh. The refreshes must come from the display and not from a timer.
- A window at rest draws nothing while another one is animated.
- An animation goes on under a modal dialog.
- Nothing is drawn after the animation has ended.

A busy machine loses refreshes, so look at the load (`uptime`) before blaming the code. A display of 60 Hz or less cannot tell the timer from
the display by the rate alone; the first check of each display does. The DevFlow Inspector's Rendering tab shows the same events for any
application (`doc/rendering-inspector-design.md`, section 5).
