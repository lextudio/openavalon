# Rendering diagnostics: do we need an inspector?

Status, 2026-12-21: the desktop inspector is implemented (phases 1 to 4 in section 7) and tested on macOS. Applications get it with the
next OpenAvalon package and the next DevFlow packages. Phones, the browser, overlays and GPU time are still a proposal. Section 9 says
what limits the frame rate today.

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

- **Over budget** means the stages took longer than one display interval. The budget defaults to 16.7 ms and can be changed; reading
  the display's real rate comes later.
- **No frames is not a problem.** An idle window shows "Idle", not "0 fps".
- **The verdict names one cause:** the stage with the largest share of the over-budget time. Below 40% it says "mixed" and lists
  the top two.

| Verdict | Where to look first |
|---|---|
| Layout | Elements arranged most often; what invalidated them |
| Other UI work | The dispatcher callbacks that took longest (their names are in the events) |
| Replay | Visuals that change every frame |
| Render | Draw calls, cache misses, atlas use |
| Waiting for a surface | The GPU or the display. We cannot tell which without GPU time |

### 5.3 The tab

| Area | Content |
|---|---|
| Top line | The verdict in words, for example "Slow because of layout", and how many recent frames were over budget |
| Buttons | Pause, Record details, Save trace |
| Frame strip | One bar per frame, coloured by stage, with a line at the budget. Click to select |
| Selected frame | Time per stage |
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
| `summary` | Verdict, over-budget count, longest frame, time per stage |
| `frames?after=N&limit=M` | Frame records, and the last sequence number **actually returned** |
| `details` start/stop | Per-element totals for one recording |
| `trace` | A Chrome-format JSON trace that Perfetto opens |
| `explain?element=…` | See 5.5 |
| `capture` | The window's content as the renderer draws it, without the title bar (`ProGpuWpfDiagnostics.TryCaptureContentPng`) |

- **The tab polls `frames` four times a second.** Extensions have no WebSocket, and this rate is enough for a bar chart.
- **AI agents get three tools:** `devflow_rendering_summary`, `devflow_rendering_details` and `devflow_rendering_explain`. They return conclusions with numbers and
  element IDs, not thousands of events.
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
| Windows | Directly | None left; not tested there yet |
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

**120 frames per second is feasible on macOS.** An experiment reached a steady 120.0 with one change: when to schedule the next frame. The
renderer needs no change for it. The experiment was not kept; the real change is described below.

Measured on an M1 Pro, one run of about three seconds each, load average 4 to 9. The built-in display runs at 120 Hz.

| Case | Today | Next frame on an 8.33 ms beat | Time between frames then (5%, median, 95%) |
|---|---|---|---|
| One rotating shape | 62.5 | **120.0** | 7.3, 8.4, 9.3 ms |
| One text change per frame | 62.5 | **120.0** | 7.1, 8.3, 9.4 ms |
| 600 text blocks arranged again in every frame | 23 to 24 | 23.5 | Not limited by timing |

### 9.1 What holds it at 62

- After each animation tick, `MediaContext` waits a fixed 10 ms (`_timeDelay`). WPF meant this for hardware without display
  synchronization. The portable path always takes it.
- `DispatcherWpfRenderScheduler.DefaultRenderInterval` and `ProGpuWpfWindowHost.PortableNativeLoopIdleDelay` are fixed at 16 ms.

Shortening both 16 ms waits to 1 ms gave 96. Replacing only the 10 ms wait gave 120. How the waits combine to exactly 16 ms today was not traced.

### 9.2 What a real change needs

1. **Use the refresh rate of the window's own display.** The surface does not do this for us. Asked for 250 or 500 frames per second it stopped
   at 120, but it also ran at 120 with the window on a 60 Hz and on a 30 Hz display. A fixed 8.33 ms would draw four times too many
   frames on the 30 Hz one.
2. **Follow a beat, not a delay.** Each deadline is the previous one plus the period, so the work time and late timers do not add up. A frame
   that is late starts a new beat.
3. **Take the beat from the display.** The macOS display link gave 120.0, 60.0 and 30.0 ticks per second on the three displays; 90% of the
   ticks came within 0.7 ms of the period. At 120 the experiment's timer ran slightly ahead of the surface, so the UI thread stood still for 5 to 6 ms of each 8.3 ms waiting for one
   (`waitForSurface`). Input and other dispatcher work wait too. Starting the frame on the display's tick should avoid most of this; it was
   not tried.
4. **Leave idle windows alone.** Only a running animation or `CompositionTarget.Rendering` asks for the next frame, so a window at rest still draws nothing.

The UI process used about 60% of one core at 62 frames per second and 73% at 120 for the rotating shape. That includes recording.

| Platform | Source of the beat | State |
|---|---|---|
| macOS | `CVDisplayLink`, or `NSView.displayLink` from macOS 14, which follows the window's screen | Rates and ticks measured; not connected |
| Linux (Wayland) | Surface frame callbacks; `wl_output` reports the rate | Both already arrive. Frame callbacks only guard presenting today, and the rate is ignored |
| Windows | The composition clock of the desktop window manager | Not examined |
| iOS, Android | `CADisplayLink` and `Choreographer` already drive the frames | Whether `MediaContext`'s 10 ms also limits them was not measured. iPhones need `CADisableMinimumFrameDurationOnPhone` for more than 60, and we do not set it |

### 9.3 What 120 does not give

- Each frame has 8.3 ms. The rotating shape and the text change need 2 to 3 ms, so they fit. A layout storm needs about 30 ms and stays at 23: arranging text takes 22 ms
  of it.
- **Not checked:** several animated windows at once, input delay, battery use, whether the panel really showed every frame, and every platform
  except macOS.
