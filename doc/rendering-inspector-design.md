# Rendering diagnostics: do we need an inspector?

Status: design, 2026-12-21. Section 4 is implemented (LibreWPF `3cce4c057`) and reaches applications with the next package that
contains it; everything else is a proposal.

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

Today, DevFlow cannot diagnose either problem, and for frame rate it is **misleading**: see 2.2.

## 2. What exists today

### 2.1 What DevFlow can and cannot answer

| Question | Today |
|---|---|
| Which element is this, where is it, what are its properties? | Yes: tree, query, hit test |
| What does the window look like? | Screenshot on Windows and macOS. None on Linux or phones |
| Is the frame rate good? | No. The number is estimated, not measured (2.2) |
| Where did a slow frame spend its time? | No |
| Which element causes layout or redraws? | No |
| Why is this text blurry? | No. Bounds only: no transform, DPI, snapping or text mode |
| Is the GPU the bottleneck? | No. No GPU time is measured anywhere |

The Linux and phone gap has a specific cause: the WPF agent looks for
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

The WPF agent does not supply a frame source, so the shared profiler estimates one from a 60 Hz assumption.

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

**Still missing:** what triggered the layout, GPU time, and a view that needs no trace viewer.

### 3.2 Blurry text or shapes

Common causes: a fractional device position, a scale transform over cached content, a `BitmapCache` or image at the wrong scale,
snapping turned off, or glyphs drawn at one scale and shown at another.

**Today.** A screenshot shows the blur, not the cause. The tree reports a scaled `TextBlock` with its unscaled width and says
nothing about the transform. A macOS screenshot is captured from the operating system, so it cannot separate "drawn blurry" from
"scaled afterwards" by the window system.

**Needed:** the `explain` answer in 5.5, and the renderer's own pixels next to the system's.

**Not tested:** fractional DPI. The test Mac offers only scale 2.

## 4. Done: WPF's own trace events are kept on every platform

WPF already describes its layout, dispatcher, animation and render work through trace events. Off Windows, LibreWPF discarded
them (`NullTraceProvider`). The change has three parts.

| Part | Where | What |
|---|---|---|
| Managed events | `WindowsBase`: `EventSourceTraceProvider.cs` | Off Windows, publishes them as the .NET event source `OpenAvalon-WPF`. Windows still uses ETW |
| Element IDs | `PresentationCore`: `SafeNativeMethodsMilCoreApi.cs` | `GetNextPerfElementId` called `wpfgfx`, which does not exist off Windows, so enabling events alone would have failed. It now uses the same process-wide atomic counter in managed code |
| Composition events | `ProGPU.Wpf`: `WpfCompositionEventSource.cs` | The stages `wpfgfx` traced itself: process queue, precompute, render, present. Published as `OpenAvalon-WPF-Composition` on every platform, with the names and numbers from `wpf-etw.man` |

Collect a trace on macOS or Linux (keywords: General, Perf, Animation, Layout, Graphics and Dispatcher; level 5 adds per-element events):

```bash
dotnet-trace collect -p <pid> --providers "OpenAvalon-WPF:0x3183:5,OpenAvalon-WPF-Composition:0x1002:4"
```

Use level 4 for frame-level timing without per-element cost.

**Format.** Managed events carry `Id` (WPF's event number) and `Arguments` (a JSON array in the order of `wpf-etw.man`). In a
`.nettrace` file both sit inside one payload field with an empty name. `PerfElementIDAssignment` maps an element ID to its type.

**Limits**

- **On Windows, the managed events still go only to ETW.** `OpenAvalon-WPF` does not exist there, so the command above records only the
  composition events, and a listener inside the process cannot see layout.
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

**Windows needs one more LibreWPF change:** publish `OpenAvalon-WPF` there too, beside ETW. Until then the recorder sees only the
composition stages on Windows, so it must report layout as "not available", never as zero.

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

Selecting an element selects it in the existing tree and outlines it in the preview. Selecting an element in the tree marks the frames
that touched it.

**Element link.** Events carry WPF's internal element ID, and the tree has DevFlow's own ID. The agent joins them by asking
`PerfService.GetPerfElementID` for an element it already holds. That method is internal, so the first version uses reflection. A small public
method in LibreWPF should replace it, because trimming breaks reflection.
The type name comes from the element itself, not from `PerfElementIDAssignment`, which is written only once for each element.

### 5.4 Routes and tools

A DevFlow extension named `openavalon.rendering`, so there is no second server or port:

| Route | Returns |
|---|---|
| `summary` | Verdict, over-budget count, longest frame, time per stage |
| `frames?after=N&limit=M` | Frame records, and the last sequence number **actually returned** |
| `details` start/stop | Per-element totals for one recording |
| `trace` | A Chrome-format JSON trace that Perfetto opens |
| `explain?element=…` | See 5.5 |
| `capture` | The renderer's own pixels |

- **The tab polls `frames` four times a second.** Extensions have no WebSocket, and this rate is enough for a bar chart.
- **AI agents get three tools:** `rendering_summary`, `rendering_details` and `rendering_explain`. They return conclusions with numbers and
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

This appears as a "Drawing" section for the element selected in the tree. It needs new code in LibreWPF.

Overlays in the application's own window (repaint flashing, changed areas, cache pages) come later, and are off unless asked for.

### 5.6 Platforms

| Platform | Reaching the data | Extra work |
|---|---|---|
| macOS, Linux | Directly | Screenshots on Linux through `capture` |
| Windows | Directly | Publish `OpenAvalon-WPF` beside ETW (5.1) |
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
| LibreWPF | Trace events (section 4), the same events on Windows, public element ID, `explain`, `capture` |
| openavalon (`src/OpenAvalon.Sdk/targets/heads`) | Phones and browser |
| wpf-labs | Recorder, extension routes, agent tools, command line |
| maui-labs fork | Rendering tab; the two profiler faults |

## 7. Phases

| Phase | Work | What it gives |
|---|---|---|
| Done | Section 4 | Real causes, with a trace viewer |
| 1 | macOS and Linux: recorder, `summary`, `frames`, `rendering_summary`; DevFlow reports real frames instead of an estimate | Agents can diagnose a low frame rate |
| 2 | The Rendering tab; managed events on Windows | People can too, on every desktop |
| 3 | Details recording, element link, trace export | Which elements, and files for bug reports |
| 4 | `explain` and `capture` | Drawing quality; screenshots on Linux |
| 5 | Phones and browser; overlays; GPU time | Full coverage |

Phase 1 needs a published package that contains section 4. **Test for phase 1:** the probe from 2.2 must report about 17 frames per
second and "layout" in the storm mode, and "Idle" when nothing changes.

GPU time is last because it is uncertain. ProGPU does not request WebGPU's optional `timestamp-query` feature today, support in the
bundled wgpu-native was not checked, and browsers
[round the values](https://developer.chrome.com/docs/web-platform/webgpu/developer-features).

## 8. Questions for the user

1. **Phases 1 to 3 are in wpf-labs and the maui-labs fork, which another session maintains.** Should that session build them?
2. **Should Release builds for phones keep event sources?** It makes field diagnosis possible but adds size. Suggested: no, with a
   documented switch.
3. **Is GPU time needed soon?** Suggested: wait until a real case points at the GPU.
