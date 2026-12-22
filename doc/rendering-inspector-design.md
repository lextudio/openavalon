# Rendering diagnostics: do we need an inspector?

Status, 2026-12-21: the desktop inspector is implemented (phases 1 to 4 in section 7) and tested on macOS. Applications get it with the
next OpenAvalon package and the next DevFlow packages. Phones, the browser, overlays and GPU time are still a proposal. Section 9 says
how high the frame rate goes and what sets it.

The question: DevFlow makes an OpenAvalon application easy to drive, but does it help with poor drawing quality, or with an
unstable or low "BPS"? "BPS" is read here as **frames per second**.

## 1. Recommendation

**No separate inspector application. Yes to one shared layer of rendering data, with several front ends.**

- The data has to come from inside the renderer. Every front end needs the same data, so produce it once, in LibreWPF and ProGPU.
- DevFlow already has the transport, the element tree, a browser UI and access for AI agents. Rendering data belongs there as an
  extension and a "Rendering" tab.
- Existing tools already draw timelines well (Perfetto, dotnet-trace viewers), and others capture GPU frames (Xcode, RenderDoc).
  Export to them; do not rebuild them.
- A second application would have to repeat the connection, the tree and the element picker, and would leave agents out.

Before this work, DevFlow could not diagnose either problem, and for frame rate it was **misleading**: see 2.2.

## 2. What existed before this work

### 2.1 What DevFlow can and cannot answer

| Question | Before |
|---|---|
| Which element is this, where is it, what are its properties? | Yes: tree, query, hit test |
| What does the window look like? | Screenshot on Windows and macOS. None on Linux or phones |
| Is the frame rate good? | No. The number is estimated, not measured (2.2) |
| Where did a slow frame spend its time? | No |
| Which element causes layout or redraws? | No |
| Why is this text blurry? | No. Bounds only: no transform, DPI, snapping or text mode |
| Is the GPU the bottleneck? | No. No GPU time is measured anywhere |

The Linux and phone screenshot gap has a specific cause, and is still open: the WPF agent looks for
`System.Windows.Media.ProGPU.ProGpuWpfScreenshot.TryCapturePng` by reflection, and LibreWPF has no such type.

### 2.2 Measured: the frame rate DevFlow reports is not real

A probe window with about 600 `TextBlock`s ran on macOS (scale 2, package preview.188) for 3 seconds per mode. The counts come
from `ProGpuWpfDiagnostics`. One complete run, load about 6 on 10 cores.

| Mode | Really presented/s | DevFlow profiler |
|---|---|---|
| Idle | 0 | 59.9 fps |
| `CompositionTarget.Rendering` handler, nothing changes | 0 (61.8 skipped) | 59.7 fps |
| One rotating `Border` | 62.2 | 59.9 fps |
| One text change per frame | 62.2 | 59.9 fps |
| Panel width toggled (layout storm) | **16.9** | **60.0 fps, 0 janky frames** |

The WPF agent did not supply a frame source, so the shared profiler estimated one from a 60 Hz assumption. It now counts presents.

Rendering is on demand: **0 frames per second is healthy when nothing changes**. The useful measure is frames that were late while
work was waiting.

### 2.3 One frame, and where each part can be read

`OnRender` and `Present` are in `LibreWPF/src/ProGPU.Wpf/ProGpuWpfWindowHost.cs`.

| Step | Readable before this work | With section 4 |
|---|---|---|
| Dispatcher work, animation tick | No | Begin/end events |
| Layout: measure, arrange, per element | No (dropped off Windows) | Begin/end events with element IDs |
| Detect changed visuals | Dirty source count | `WClientUcePrecompute` |
| Replay changed visuals into the retained scene | Replay counts | `WClientUceProcessQueue` |
| Acquire the surface | Native MIL renderer only | Gap before `WClientUceRenderBegin` |
| Compile, upload, encode, submit | CPU totals of the latest frame | `WClientUceRender`, as one block |
| Present call | Native MIL renderer only | `WClientUcePresent` |
| GPU execution | No | No |
| On screen | No | No |

Two limits to keep in mind:

- **Present returned is not displayed.** Real display time needs a platform API on each system.
- **Submit-to-completion is not GPU time.** It includes queueing.

`ProGpuWpfDiagnostics` also exposes scene-cache hits and the first miss reason, atlas use, memory, surface geometry, and who asked
for each frame. All of it is the latest value or a running total. There is no per-frame history and no link to elements.
Phones and the browser use `LibreWpfSurfaceHost`, not the window host, so these APIs do not reach them.

Two readings to distrust: `RecordedCommandCount` was 0 in every mode although 5 draw calls were made, and the page-miss
reason is only the first one in a frame.

## 3. Two problems, worked through

### 3.1 Low or uneven frame rate (the layout storm above)

**Before.** DevFlow says 60 fps. `ProGpuWpfDiagnostics` says 16.9 fps and 1.9 ms of compositor CPU per frame. So the time is
somewhere else, and nothing says where.

**With section 4.** `dotnet-trace` attached to the same probe for 7 seconds, 23 layouts:

| Stage | Median | Longest |
|---|---|---|
| Whole layout | 82.7 ms | 121.9 ms |
| — Measure | 11.0 ms | 18.8 ms |
| — Arrange | **72.5 ms** | 102.8 ms |
| Replay into the scene (all frames) | 0.9 ms | 25.5 ms |
| Render (all frames) | 1.8 ms | 11.9 ms |
| Present call (all frames) | 0.02 ms | 0.1 ms |

Per-element events give the cause: arranging the 604 `TextBlock`s took 1,417 of the 1,838 ms spent in layout (77%, without time in
child elements). The answer is now direct: arranging the text on every toggle, not the GPU or the compositor. System load was high (about 28) and verbose tracing adds its own cost, so read these as proportions,
not as performance figures.

**With the inspector (section 5).** The Rendering tab shows the same answer live, without a trace viewer.

**Still missing:** what triggered the layout, and GPU time.

### 3.2 Blurry text or shapes

Common causes: a fractional device position, a scale transform over cached content, a `BitmapCache` or image at the wrong scale,
snapping turned off, or glyphs drawn at one scale and shown at another.

**Before.** A screenshot shows the blur, not the cause. The tree reported a scaled `TextBlock` with its unscaled width and said
nothing about the transform. A macOS screenshot is captured from the operating system, so it cannot separate "drawn blurry" from
"scaled afterwards" by the window system.

**Now:** the `explain` answer in 5.5, and `capture`, which returns the renderer's own pixels to compare with the screenshot.

**Not tested:** fractional DPI. The test Mac offers only scale 2.

## 4. Done: WPF's own trace events are kept on every platform

WPF already describes its layout, dispatcher, animation and render work through trace events. Off Windows, LibreWPF discarded
them (`NullTraceProvider`). The change has three parts.

| Part | Where | What |
|---|---|---|
| Managed events | `WindowsBase`: `EventSourceTraceProvider.cs` | Publishes them as the .NET event source `OpenAvalon-WPF`. On Windows ETW gets them too |
| Element IDs | `PresentationCore`: `SafeNativeMethodsMilCoreApi.cs` | `GetNextPerfElementId` called `wpfgfx`, which does not exist off Windows, so enabling events alone would have failed. It now uses the same process-wide atomic counter in managed code |
| Composition events | `ProGPU.Wpf`: `WpfCompositionEventSource.cs` | The stages `wpfgfx` traced itself: process queue, precompute, render, present. Published as `OpenAvalon-WPF-Composition` on every platform, with the names and numbers from `wpf-etw.man` |

Collect a trace (keywords: General, Perf, Animation, Layout, Graphics and Dispatcher; level 5 adds per-element events):

```bash
dotnet-trace collect -p <pid> --providers "OpenAvalon-WPF:0x3183:5,OpenAvalon-WPF-Composition:0x1002:4"
```

Use level 4 for frame-level timing without per-element cost.

**Format.** Managed events carry `Id` (WPF's event number) and `Arguments` (a JSON array in the order of `wpf-etw.man`). In a
`.nettrace` file both sit inside one payload field with an empty name. `PerfElementIDAssignment` maps an element ID to its type.

**Limits**

- **On Windows, `OpenAvalon-WPF` needs LibreWPF `20a40fcf2` or later.** With `3cce4c057` alone, the managed events go only to ETW there.
- Element type names are written when an element first gets an ID. A second session in the same process does not repeat them.
- `wpfgfx`'s detailed drawing events (`DWMDraw_*`, intermediate targets, software fallback) have no equivalent yet.
- On phones and in the browser, replay, precompute and render events come from the shared composition target. Present does not:
  it happens in the platform entry code.
- Release builds for iOS, NativeAOT and the browser may have event sources switched off (`EventSourceSupport`). Not checked.

**Checked:** four new tests (`WpfTraceEventSourceTests`), and one real window on macOS with no lost events. The whole
`ProGPU.Wpf.Tests` run has 59 failures on this Mac: 45 need native ProGPU libraries that are not beside the tests, and the other 14
are source-text checks and platform tests outside the changed code.
**Not checked:** Windows, Linux, phones, the browser, NativeAOT, the native MIL renderer, and the cost while tracing is off (one
field check per event site, as before).

## 5. The inspector

It is a **Rendering tab in the DevFlow Inspector**, next to Layout, Logs and Network. It must answer three questions, in this order:

1. Is the application slow now, and which stage is to blame?
2. Which elements cause it?
3. Why does this element look wrong?

### 5.1 How the data flows

```text
WPF and renderer events  ->  recorder in the DevFlow agent  ->  extension routes  ->  Rendering tab
(section 4, in process)      (joins events into frames)                          ->  AI agent tools
                                                                                 ->  trace file
```

The recorder is a .NET `EventListener` inside `LeXtudio.DevFlow.Agent.LibreWpf`. The events arrive in process, so on macOS and Linux the
first version needs no further change in LibreWPF and no external tool. An application without DevFlow has no recorder, and its events stay off.

**On Windows**, LibreWPF `20a40fcf2` publishes `OpenAvalon-WPF` beside ETW. With an older OpenAvalon version the recorder sees only the
composition stages there. The tab and the verdict then say that layout is not available. The routes set `hasWpfStages` to false and still
carry zeros for those stages, which a client must ignore.

The native MIL draws there by default, and it has no `OpenAvalon-WPF-Composition` source. The recorder then builds frames from WPF's own
events: Precompute (11055, 11056) is "find changes" and Compile (11057, 11058) is "replay". The commit to MIL's thread (11060) ends the
UI thread's work for a frame, and MIL's answer (11061) counts the frame, unless its result is `NOPRESENT`. One answer is for all windows
of a UI thread, so they count as one window with a negative number. Rendering and presenting happen on MIL's thread and their time is
unknown: `hasRendererStages` is false. With the managed renderer (`OPENAVALON_WINDOWS_MANAGED_RENDERER=1`, see
[openavalon-sdk-design.md](openavalon-sdk-design.md)) every stage is there, as on macOS and Linux.

| Mode | Event level | Used for |
|---|---|---|
| Off (default) | None | Nobody is looking |
| Live | 4 | Stage times for each frame. Starts when the tab opens or a tool asks, and stops when nobody has read for 10 seconds |
| Details | 5 | Per-element times. The user starts it; it stops after 5 seconds, because it slows the application |

### 5.2 One frame

A frame is the UI-thread work since the previous present, up to and including its own present. Idle time is not counted. Nested
events are subtracted, so the stages add up to the frame.

| Stage | From |
|---|---|
| Measure, Arrange | `WClientMeasure`, `WClientArrange` |
| Animation | `WClientTimeManagerTick` |
| Other UI work | `WClientUIContextDispatch`, minus the stages inside it |
| Find changes | `WClientUcePrecompute` |
| Replay | `WClientUceProcessQueue` |
| Wait for a surface | The gap between Replay and Render |
| Render | `WClientUceRender` |
| Present | `WClientUcePresent` |

The recorder keeps the last 600 frames as fixed-size records in a preallocated ring.

- **Over budget** means the stages took longer than one display interval. The budget is one refresh of the display that
  the window is on, and 16.7 ms where the display's rate is unknown. It can be changed.
- **Missed refreshes** are those that got no frame although an animation wanted one. A gap alone means nothing, because WPF draws on
  demand. So a gap counts only when WPF had scheduled its next animation step for the next refresh (`WClientScheduleRender`), and only
  since the window's last pass that found nothing to draw.
- **Late is not slow.** A refresh missed before a frame whose work fitted into the budget points at the frame pacing or a busy system, not at
  the application. When most of the missed refreshes are of this kind, and at least 2% of all refreshes, the verdict says "Late, not slow".
- **Garbage collection** stops every thread, so its time hides in whatever stage was running. Each frame carries the pauses since the window's
  previous present (`GC.GetTotalPauseDuration`). The verdict blames them when pauses of at least half the lost time precede most late refreshes,
  when most slow frames would have fitted without them and they are at least 25% of those frames, or when they are at least 40% of the time in slow frames.
- **No frames is not a problem.** An idle window shows "Idle", not "0 fps".
- **The verdict names one cause:** the stage with the largest share of the over-budget time. Below 40% it says "mixed" and lists
  the top two.

| Verdict | Where to look first |
|---|---|
| Layout | Elements arranged most often; what started the layouts (5.4, `details`) |
| Garbage collection | What the application allocates in every frame |
| Other UI work | The dispatcher callbacks that took longest (their names are in the events) |
| Replay | Visuals that change every frame |
| Render | Draw calls, cache misses, atlas use |
| Late | The frame pacing (section 9), the load of the system |
| Waiting for a surface | The GPU or the display. We cannot tell which without GPU time |

Two events of our own in `OpenAvalon-WPF-Composition` carry the refreshes. `FrameRefresh` (20001) follows a present with the display, its
period and the number of the refresh. `FrameSkipped` (20002) is a pass that found nothing to draw. Only macOS and Linux
(Wayland) write `FrameRefresh`; elsewhere the summary gives no display rate and no missed refreshes, instead of zero.

### 5.3 The tab

| Area | Content |
|---|---|
| Top line | The verdict in words, for example "Slow because of layout", the display's rate, missed refreshes, and how many recent frames were over budget |
| Buttons | Pause, Record details, Save trace |
| Frame strip | One bar per frame, coloured by stage, with a line at the budget. A mark at the top means that refreshes were missed before the frame. Click to select |
| Selected frame | Time per stage, and the garbage collection within it |
| What started a layout | The application's method, what it set, the first element, and how often. Part of a details recording |
| Most expensive elements | Grouped by type, then by element. Needs a details recording; until then it offers to make one |

Selecting an element selects it in the existing tree, outlines it in the preview and explains its drawing (5.5). Marking the frames that
touched it was planned but is not built: it needs a details recording that runs all the time.

The bars show six groups, because ten colours cannot be told apart; the table shows every stage. The table also gives the time **since
the previous frame**. It is longer than the work when the application waited, so a slow frame and a late frame look different.

**Element link.** Events carry WPF's internal element ID, and the tree has DevFlow's own ID. The agent joins them by asking
`PerfService.GetPerfElementID` for an element it already holds. That method is internal, so the agent uses reflection. A trimmed
application would have no links to single elements, and would name only the types of elements that got their ID during the recording. Not
tested.
The type name comes from the element itself when it can be found. `PerfElementIDAssignment`, which is written only once for each element, is
the fallback.

### 5.4 Routes and tools

A DevFlow extension named `openavalon.rendering`, so there is no second server or port:

| Route | Returns |
|---|---|
| `summary` | Verdict, display rate, missed refreshes, over-budget count, longest frame, time per stage |
| `frames?after=N&limit=M` | Frame records, and the last sequence number **actually returned** |
| `details` start/stop | Per-element totals for one recording, and `layoutStarts` |
| `trace` | A Chrome-format JSON trace that Perfetto opens |
| `explain?element=…` | See 5.5 |
| `capture` | The window's content as the renderer draws it, without the title bar (`ProGpuWpfDiagnostics.TryCaptureContentPng`) |

- **The tab polls `frames` four times a second.** Extensions have no WebSocket, and this rate is enough for a bar chart.
- **AI agents get three tools:** `devflow_rendering_summary`, `devflow_rendering_details` and `devflow_rendering_explain`. They return conclusions with numbers and
  element IDs, not thousands of events.
- **`layoutStarts` names the code, not only the element,** for example `MainWindow.OnTick` → `FrameworkElement.Width`. WPF writes
  `WClientLayoutInvalidated` inside the call that makes its empty measure queue non-empty, so the recorder reads the stack there and takes the first
  method that belongs to neither .NET nor OpenAvalon. Without one it says "An animation" or "WPF itself". Limits: only the first invalidation of each
  layout is seen, an arrange that was invalidated alone writes no event, and a method that the JIT inlined is reported as its caller.
- **Trace format:** Chrome JSON first, because it is simple. Perfetto treats it as a legacy format and recommends
  [TrackEvent](https://perfetto.dev/docs/getting-started/other-formats), so move there if we outgrow it.
- **Do not store stages as DevFlow profiler spans.** Reading the upstream code found two faults: `ProfilerSessionStore.AddSpan`
  moves a span to start after the previous one ended, which breaks nested spans, and `ProfilerRingBuffer.ReadAfter` can skip items
  when a limit cuts the answer short.

**Where the web code goes.** The Inspector's page is plain JavaScript in the maui-labs fork
(`src/Cli/Microsoft.Maui.Cli/DevFlow/Inspector/Web`), which wpf-labs embeds. The tab is a new file, `inspector-rendering.js`, plus one line in
`inspector.html` and one proxy route in `InspectorServer.cs`. It stays hidden unless the agent offers the extension, so MAUI users see no
change.

### 5.5 "Explain this element"

One answer for drawing quality, for a single element:

- the full transform to device pixels, and the fractional part of its position;
- layout rounding and device-pixel snapping, and where each was set;
- text formatting and rendering mode, and the size its glyphs were drawn at;
- cache scale, or image pixels against device pixels;
- a plain list of findings, such as "drawn at 1x, shown at 1.13x".

This appears as a "Drawing" section for the element selected in the tree. The agent computes it from WPF's public properties and transforms; LibreWPF needed no change.

Overlays in the application's own window (repaint flashing, changed areas, cache pages) come later, and are off unless asked for.

### 5.6 Platforms

| Platform | Reaching the data | Extra work |
|---|---|---|
| macOS, Linux | Directly | Screenshots on Linux through `capture` |
| Windows | Directly | None left. Tested with both renderers; `capture` needs the managed one |
| iOS simulator | `localhost` | Present event in the entry code; event sources kept in Release |
| iOS device | Needs a tunnel | Same |
| Android | `adb forward` | Same |
| Browser | A page cannot accept connections | It must connect out, or offer the trace as a download |

### 5.7 What to borrow

| Tool | Take | Leave |
|---|---|---|
| [WPF Perforator](https://learn.microsoft.com/en-us/previous-versions/dotnet/netframework-4.0/ms742196(v=vs.100)) | Repaint tinting | A separate application |
| [Avalonia](https://api-docs.avaloniaui.net/docs/T_Avalonia_Rendering_RendererDiagnostics) | Overlays as a simple flag; layout and render time graphs | |
| [Flutter DevTools](https://docs.flutter.dev/tools/devtools/performance) | A bar per frame, and advice for a slow one | |
| [Chrome](https://developer.chrome.com/docs/devtools/rendering/performance) | Paint flashing, layer borders | |
| [dotnet-trace](https://learn.microsoft.com/dotnet/core/diagnostics/dotnet-trace) | Our events next to CPU samples | |
| [RenderDoc](https://renderdoc.org/docs/getting_started/faq.html) | Vulkan and D3D frame capture on Windows, Linux and Android | Does not support Metal |
| [Xcode Metal capture](https://developer.apple.com/documentation/metal/mtlcapturemanager) | GPU detail on Apple systems | Needs to be enabled per process |
| Snoop, Visual Studio Live Visual Tree | Property origin ("where was this set?") | From general knowledge; not researched |

## 6. Who owns what

| Repository | Part |
|---|---|
| ProGPU | Cache-miss reasons per visual, GPU timestamps, atlas image |
| LibreWPF | Trace events (section 4), the same events on Windows, `capture` |
| openavalon (`src/OpenAvalon.Sdk/targets/heads`) | Phones and browser |
| wpf-labs | Recorder, extension routes, `explain`, agent tools |
| maui-labs fork | Rendering tab; the two profiler faults |

## 7. Phases

| Phase | Work | State |
|---|---|---|
| 0 | Section 4 | Done, LibreWPF `3cce4c057` |
| 1 | Recorder, `summary`, `frames`, `devflow_rendering_summary`; DevFlow reports real frames instead of an estimate | Done, wpf-labs `1de591a` |
| 2 | The Rendering tab; managed events on Windows | Done, maui-labs fork and LibreWPF `20a40fcf2` |
| 3 | Details recording, element link, trace export | Done, wpf-labs `1de591a` |
| 4 | `explain` and `capture` | Done, except for the native MIL renderer, which `capture` does not support |
| 5 | Phones and browser; overlays; GPU time | Not started |

**Checked on macOS** with the probe from 2.2: an animation shows 62.5 frames per second against 62.3 counted by the window itself, the layout
storm shows 24 against 23.2 and blames layout, and a window at rest shows "Idle". The storm's 17 frames per second in 2.2 were measured
under a different load. **Not checked:** Windows, Linux, trimmed or NativeAOT applications, and what live recording costs.

GPU time is last because it is uncertain. ProGPU does not request WebGPU's optional `timestamp-query` feature today, support in the
bundled wgpu-native was not checked, and browsers
[round the values](https://developer.chrome.com/docs/web-platform/webgpu/developer-features).

## 8. Questions for the user

1. **Should Release builds for phones keep event sources?** It makes field diagnosis possible but adds size. Suggested: no, with a
   documented switch.
2. **Is GPU time needed soon?** Suggested: wait until a real case points at the GPU.

## 9. How high can the frame rate go?

**On macOS an animated window draws in step with the display it is on:** 120, 60 or 30 frames per second on displays with those rates. Before,
it drew about 62 on every display. Other platforms keep the old timing.

Measured on an M1 Pro with three displays, load average 4 to 6, windows of 1100 by 700:

| Case | Before | Now |
|---|---|---|
| One rotating shape, 120 Hz display | 62 | 119 |
| The same window moved to the 60 Hz display | 62 | 60 |
| The same window moved to the 30 Hz display | 62 | 30 |
| Two animated windows on the 120 Hz display | 92 and 91 | 100 to 117 and 117 to 120 |
| An animated modal dialog, 120 Hz display | 61 | 117 to 120 |
| 600 text blocks arranged again in every frame | 18 to 20 | 18 to 22, not limited by timing |
| A main window's animation under a modal dialog, 120 Hz display | 0 | 115 to 120 |
| A window at rest while another one animates | 89 | 0 |
| A window at rest | 0 | 0 |

"Before" is the old timing in every row. Two windows woke each other then, so together they drew more often than the 62 of a single one.

### 9.1 What held it at 62

- After each animation tick, `MediaContext` waited a fixed 10 ms (`_timeDelay`). WPF meant this for hardware without display
  synchronization. The portable path always took it, and still does where no display clock is available.
- `DispatcherWpfRenderScheduler.DefaultRenderInterval` and `ProGpuWpfWindowHost.PortableNativeLoopIdleDelay` are fixed at 16 ms.

The surface does not limit a window to its display's rate: asked for more, it ran at 120 on the 60 Hz and 30 Hz displays too. So the rate has to
come from the display itself.

### 9.2 How it works

1. **A clock for each display.** `MacDisplayLink` wraps Core Video's display link. Every refresh reports the display's current period, so a
   new display mode needs no extra handling. The clock stops half a second after the last frame.
2. **Each window finds its display.** `WpfFramePacer` asks for the window's screen at most every 250 ms while the window draws.
3. **One frame for each refresh.** A window that has already drawn in this refresh waits for the next one. The refresh wakes the window's loop, so
   the UI thread no longer stands still in the surface: `waitForSurface` is 1.1 to 1.9 ms per frame at 120, against 5 to 6 ms with a timer.
4. **The next animation step is at the next refresh.** All windows share one animation clock, which follows the fastest display that is
   drawn on. Each window still limits its own frames.
5. **A display that goes silent holds nothing back.** After four missing refreshes the old timing applies again.

### 9.3 Input delay

Time from a mouse move to the presented frame while one shape rotates, median and 95%, 40 moves for each case:

| Display | Before | Now |
|---|---|---|
| 120 Hz | 11.6, 19.1 ms | 10.3, 15.5 ms |
| 60 Hz | 12.1, 19.3 ms | 13.4, 22.9 ms |
| 30 Hz | 12.3, 20.3 ms | 22.3, 38.3 ms |

On a slow display an animated window now waits for the refresh before it draws the result of input. The old frames were presented sooner, but
a 30 Hz display shows only every second one of them. The delay until the picture is on the glass was not measured.
With two animated windows at 120 the median was 14 to 16 ms, against 11 before: the two together use most of the UI thread's time.

### 9.4 What guards it

`tests/FramePacing` animates a window on every display of this Mac and fails when it does not draw once for each refresh, when a window at rest
draws, or when a modal dialog stops the animation below it. It reads the display's rate from Core Graphics, not from OpenAvalon. It takes
half a minute and runs only on a workstation, because GitHub's macOS machines are scarce and have no real display. With the pacing
switched off, 7 of its 14 checks failed: 62 frames per second on the 120 Hz display.

On Linux `linux.sh` runs the same checks in a sway without a screen. Until December 2026 a modal dialog could stop the animation below it for good
there (4 of 5 runs), and on X11 too. There were two causes: the dialog's loop never took up a frame request that the window had refused, and
the dispatcher queue, which all windows of a thread share, stood still when an operation from that queue had opened the dialog.
A third cause showed on every system when the dialog was opened inside WPF's own render operation (`CompositionTarget.Rendering`,
an animation's `Completed`, `SizeChanged`): `MediaContext` waited for that operation to end. The check now opens a dialog from ten places.

### 9.5 What is left

- Animation, layout and drawing share the UI thread. At 120 a frame has 8.3 ms; the rotating shape needs 3 to 5 ms of it, a layout storm about 30 ms.
- **Not checked:** changing a display's mode, sleep or unplugging while a window animates (unit tests with a simulated clock only), battery
  use, and whether the panel really showed every frame.

| Platform | Source of the beat | State |
|---|---|---|
| macOS | `CVDisplayLink` | Done |
| Linux (Wayland) | Surface frame callbacks; `wl_output` reports the rate | Done, checked with sway only: 62 before and 88 to 111 now at 120 Hz with software rendering. A compositor reports only after a frame, so the refreshes in between are counted from the time |
| Linux (X11) | The Present extension | Not examined. WPF's 10 ms step gives about 62. A window at rest still draws about 7 times a second; the cause is not known |
| Windows | WPF's own native renderer, not this window loop | Nothing to do. In a virtual machine at 60 Hz the render ticks match stock WPF (39 to 45 a second against 38 to 59), and a dialog does not stop them. There is no `OpenAvalon-WPF-Composition` source, so `tests/FramePacing` sees no frames there |
| iOS, Android | `CADisplayLink` and `Choreographer` already drive the frames | Whether `MediaContext`'s 10 ms also limits them was not measured. iPhones need `CADisableMinimumFrameDurationOnPhone` for more than 60, and we do not set it |
