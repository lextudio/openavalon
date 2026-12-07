# Mobile app model: gap matrix (first pass, 2026-12-06)

Scope: the LibreWPF.Sdk generated heads (`LibreWPF.Sdk.Entry.iOS.cs`, `LibreWPF.Sdk.Entry.Android.cs`,
`LibreWPF.Sdk.SurfaceHost.cs`, SDK 0.1.0-preview.69.92.1) against Avalonia 12.0.5 (source in
`LibreWPF/external/ProGPU/external/Avalonia`) and Uno 7 (docs; most Uno rows still to be verified in `unoplatform/uno`).

Observed = run on the iOS simulator (iPhone 17, iOS 26.5) and, from row #2 on as each row was fixed, the Android
emulator (arm64, API 35). The first pass ran iOS only; Android rows then came from reading the code.

Verdict: **map** = reuse an existing WPF API; **svc** = new API outside the WPF surface (separate namespace or package);
**win** = candidate member or attached property on `Window`; **fix** = an implementation bug, no API needed.

| # | Concern | LibreWPF today | Observed | Avalonia 12 | Uno 7 | Verdict |
|---|---|---|---|---|---|---|
| 1 | Foreground / background | **Fixed** (LibreWPF `eaf66eb97`): iOS `sceneDidBecomeActive:`/`sceneWillResignActive:` and Android `OnResume`/`OnPause` raise `Application.Activated`/`Deactivated` and the active window's `Activated`/`Deactivated` (`IsActive`), in Win32 order; background is reported by `LibreWPF.Hosting.AppLifecycle` (#3) | iOS simulator and Android emulator, launch then away then back: `Application.Activated`, `Window.Activated`, `Window.Deactivated`, `Application.Deactivated`, `EnteredBackground`, `LeavingBackground`, `Application.Activated`, `Window.Activated` | `IActivatableLifetime.Activated/Deactivated` with `ActivationKind.Background`, from `OnStart`/`OnStop` and the `UIApplication` notifications | `CoreApplication.EnteredBackground/LeavingBackground`, `Window.Activated/VisibilityChanged` | **map** (done); the background reason is in **svc** (#3). Resign-active alone (iOS alert, Android dialog) not run |
| 2 | GPU work in background | **Fixed** (LibreWPF `aa8d39ccb`): iOS pauses the `CADisplayLink` on `sceneDidEnterBackground:` and resumes it with a full redraw on `sceneWillEnterForeground:`; Android stops the Choreographer loop in `OnStop` and restarts it in `OnStart` | iOS simulator: paused in the background, redrawn and tappable after return. Android emulator: no frames for 10 s after Home, frames resume after relaunch | Pauses the renderer on deactivation | The Skia renderer pauses (not documented) | **fix** (done; still to check on an iOS device) |
| 3 | Suspend (save state) | **Added** (LibreWPF `eaf66eb97`): the generated `LibreWPF.Hosting.AppLifecycle` has `IsInBackground`, `EnteredBackground` (save state synchronously before returning; iOS `sceneDidEnterBackground:`, Android `OnStop`) and `LeavingBackground` | Raised once per transition on both platforms (see #1) | No Suspending; apps use `Deactivated` | `CoreApplication.Suspending` (synchronous, mobile only) | **svc** (done); no deferral or deadline API yet. `Application.SessionEnding` is the wrong semantics |
| 4 | Restore after process kill | A killed app starts cold: `savedInstanceState` is ignored and there is no iOS state restoration, so apps save in `AppLifecycle.EnteredBackground` (#3). Android also ends the process when the app ends (LibreWPF `db9e29808`), so a launch after Back starts WPF afresh instead of crashing in the cached process | Android: Home, `kill -9`, relaunch -> new process, `Application.Startup`; Back (`Application.Exit`) then relaunch -> new process. iOS simulator: background (`EnteredBackground`), `simctl terminate`, relaunch -> `Application.Startup` | None built in | None built in; persist in Suspending | **svc** (documented: persist in #3) |
| 5 | Android surface lost or recreated | **Fixed** (LibreWPF `aa8d39ccb`): `SurfaceDestroyed` detaches the swapchain and releases the native window, keeping the Dawn device and the WPF tree; the next `SurfaceChanged` attaches the new surface to the same device. The generated `[Activity]` already declares `ConfigurationChanges`, so rotation does not recreate it. An activity that is recreated anyway (an undeclared change such as a per-app locale) attaches its new surface to the process's Dawn device and WPF host (LibreWPF `db9e29808`; it used to start WPF again and crash) | Android emulator: Home then relaunch logged the detach and re-attach; UI redrawn and a tap raised `Click`. `cmd locale set-app-locales` four times: same process, frames resume, taps counted | Re-attaches the surface | Handled by the renderer | **fix** (done; rotation handled in place, see #6) |
| 6 | Rotation / size change | Works: iOS resizes on every frame and follows `SafeAreaInsetsDidChange`; Android handles the rotation in place (`ConfigurationChanges` in the generated `[Activity]`) through `SurfaceChanged` and the window insets. The orientations an app allows stay in its own `Info.plist` / `[Activity(ScreenOrientation)]` | iOS simulator (XsgApp now allows landscape): safe area `0,62,0,34` -> `62,0,62,20`, content 402x778 -> 750x382, a tap in landscape raised `Click`, back to portrait restored both. Android emulator (`user_rotation`): safe area `0,48.8,0,24` -> `48.8,24,0,24`, content 411x842 -> 866x363, taps in landscape counted, back to portrait restored | `Screens`, `TopLevel` size | `DisplayInformation.OrientationChanged`, `AutoRotationPreferences` | **map** to `Window.SizeChanged` (done, no API needed); preferred orientation stays in the platform manifest |
| 7 | Safe area | **Added** (LibreWPF `989d0f36b`): the host pads each window (its `BorderThickness`) and also publishes the insets as the read-only `LibreWPF.Hosting.PlatformInsets.SafeAreaInsets` attached property; `PlatformInsets.AppliesSafeArea=false` draws edge to edge. iOS now also follows `SafeAreaInsetsDidChange` (it read the insets once before) | iOS simulator: `0,62,0,34`, content 402x778 of 874 pt; Android emulator: `0,48.8,0,24`, content 411x842 of 914 dp. Rotation in #6; opt-out not run | `TopLevel.InsetsManager.SafeAreaPadding` + `SafeAreaChanged`, `DisplayEdgeToEdgePreference`, `SystemBarColor` | `ApplicationView.VisibleBounds`, Uno.Toolkit `SafeArea` | **svc** (done): attached properties in the SDK rather than members on `Window`; change notification is the property's own |
| 8 | Soft keyboard | **Added** (LibreWPF `989d0f36b`): iOS `UIKeyboard` frame notifications and the Android IME inset (`AdjustNothing`, so the surface is not panned or resized) give the read-only `PlatformInsets.InputPaneOccludedRect`; the host shrinks the layout area above the keyboard unless `PlatformInsets.AvoidsInputPane=false`. Text input bridge **added** (LibreWPF `d37e54899`): a focused, editable `TextBoxBase` or `PasswordBox` raises the keyboard (iOS `UIKeyInput`, Android `InputConnection`) with traits from `InputScope`, password and `AcceptsReturn`; typed text, delete and Enter arrive as WPF input. Input method composition **added** (LibreWPF `e007a0199`): iOS `UITextInput` over the marked text and the Android composing text show pinyin/kana inline and commit the chosen text; the iOS candidate bar follows the WPF caret. Selection and clipboard **added** (LibreWPF `bf9db6051`): a long-press selects a word with two draggable handles and the native edit menu (iOS `UIEditMenuInteraction`, Android floating `ActionMode`); tapping the caret offers Paste and Select All; WPF's `Clipboard` uses `UIPasteboard` / `ClipboardManager`. Not yet: autocorrect replacement of earlier text (the keyboard sees only the composition), word select and handles in a `RichTextBox`, and an underline under the composing text. CJK glyphs on Android **added** (LibreWPF `0e1bd60eb`, ProGPU `31cf353c4`): the default composite fonts fall back to the Noto Sans CJK families, and ProGPU reads their CFF2 outlines (default instance). Floating cards keep their template across re-layouts and centre above the keyboard | `XSG_KEYBOARD=1` (`App/InsetsProbe.cs`, through a hidden native text field): iOS occluded `0,539,402,335`, content 778 -> 477 -> 778; Android occluded height 336.4, content 842 -> 529 -> 842. `XSG_TEXT=1` (`App/TextProbe.cs`): iOS typed "Hi Lex", delete, decimal pad for Amount, secure keyboard for Password, Done raises Enter; Android Gboard keys and `adb input text` both type, delete and the check key work, number keyboard for Amount. Pinyin: iOS Simplified Pinyin `ni hao` inline, candidate 你好 committed; Android Gboard pinyin (inline composing on) `name=ni hao` one change per key, candidate 你好 committed and drawn from `NotoSansCJK-Regular.ttc`. Selection: Android long-press, handle drag, Cut/Copy/Paste/Select all, copied text shown in Gboard's clipboard; iOS `simctl pbcopy` text pasted from the menu, long-press selected "the", Copy -> `simctl pbpaste` printed it | `TopLevel.InputPane.OccludedRect`, `StateChanged` with animation | `InputPane.Showing/Hiding/OccludedRect` | **svc** (done; autocorrect and RichTextBox selection open) |
| 9 | Dark mode / font scale | **Dark mode added** (LibreWPF `079d6f22a`): `LibreWPF.Hosting.PlatformTheme` registers as the portable system theme source, so `ThemeMode.System` follows the phone, and gives `IsDark` and `Changed` for apps with their own dictionaries (iOS trait collection, Android night mode; the activity now handles `uiMode` instead of being recreated). **Font scale added** (LibreWPF `abcbce253`): `PlatformTheme.FontScale` (1.0 = default; Android font scale, iOS Dynamic Type as the scaling of 17 pt body text) with `Changed`; the Android activity handles `fontScale` in place. The host does not apply it (WPF sizes are absolute): apps scale their own font sizes | XsgApp swaps its Fluent Light/Dark dictionary on `Changed`: iOS (`simctl ui appearance`) and Android (`cmd uimode night`) switch both ways while running, status/bar icons follow; Android keeps the same activity. XsgApp sets `Window.FontSize` from `FontScale`: Android `font_scale 1.3` gives `FontScale=1.3` in the same process and larger inherited text; iOS `content_size extra-extra-large` gives 1.18. `ThemeMode.System` with the in-box Fluent not run | `PlatformSettings.ColorValuesChanged`, `ActualThemeVariant` | `RequestedTheme`, `ActualThemeChanged`, `UISettings.TextScaleFactor` | **map** (`ThemeMode.System`) plus **svc** (`PlatformTheme`), done for dark mode and font scale; `SystemParameters.HighContrast` open |
| 10 | Back | **Added** (LibreWPF `1758f714c`): Android back first raises the bubbling routed event `LibreWPF.Hosting.PlatformNavigation.BackRequested` from the focused element (else the page) of the window on top; handled, the window stays; unhandled, it closes as before (`Closing` can cancel) | `XSG_BACK=1`, two `keyevent BACK`: `BackRequested #1 handled=True` with the activity still resumed, then `#2 handled=False`, `Window.Closing`, `Window.Closed`, `Application.Exit` | `TopLevel.BackRequested` routed event | `SystemNavigationManager.BackRequested` | **svc** (done) |
| 11 | Deep links / file open | **Links added** (LibreWPF `3981e52b4`): `AppLifecycle.LaunchUri` (set before `Startup`) and `AppLifecycle.UriActivated` from the iOS scene URL contexts and the Android launch intent / `OnNewIntent` (the activity is now single-top); the app declares its schemes (`CFBundleURLTypes`, an `[IntentFilter]` on its partial `LibreWpfActivity`). File open and universal links / verified app links not done | `xsg://` (`Info.plist`, `Platforms/Android/DeepLinks.cs`): cold start logs `LaunchUri`, a link to the running app logs `UriActivated` on both platforms; Android reuses the running activity | `ActivationKind.OpenUri/File`, `ProtocolActivatedEventArgs` (from `OpenUrlContexts` / `OnNewIntent`) | `ProtocolActivatedEventArgs` | **svc** (done for links) |
| 12 | Memory pressure | **Added** (LibreWPF `3981e52b4`): `AppLifecycle.MemoryPressure` from the iOS memory warning and Android `onTrimMemory` (running low, critical, complete) / `onLowMemory`. The host does not drop its own caches yet: ProGPU has no trim API for the WPF render path | Android `am send-trim-memory RUNNING_LOW` logs `MemoryPressure`; iOS not run (simctl cannot raise a memory warning) | None in core | `MemoryManager` | **svc** (done); host cache trimming is a ProGPU **fix**, open |
| 13 | Multiple scenes / windows | One scene and one surface; extra windows float as cards | — | One `TopLevel` per view | Single window on mobile | Defer; iPad multi-scene would map to separate `Window` objects later |
| 14 | Background execution, push, permissions, share | None | — | Not in core (`Launcher` only) | Not implemented on mobile; use native APIs | Out of scope for the WPF types: native code or a separate package |

## What this suggests

- Most of the gaps are **fix** or **svc**. The safe area (#7) and the keyboard occlusion (#8) are per-window layout
  facts, but read-only attached properties in the SDK (`PlatformInsets`, LibreWPF `989d0f36b`) cover them without new
  `Window` members. Avalonia puts both on `TopLevel`, its equivalent of the window root.
- Lifecycle (#1, #3) should go through the existing `Application`/`Window` activation events plus one small service for
  the reason and the suspend deadline. Avalonia (on the lifetime) and Uno (on `CoreApplication`) both keep it off the
  window type.
- Priority order: #2 and #5 (device crashes and lost surfaces; fixed in LibreWPF `aa8d39ccb`), then #1/#3 (done in `eaf66eb97`), #7/#8 (insets done in `989d0f36b`, text input in `d37e54899`, composition in `e007a0199`), then #9 (dark mode done in `079d6f22a`, font scale in `abcbce253`).

## Still to verify

- iOS on a physical device for #2.
- The Uno rows against `unoplatform/uno` source (`CoreApplication`, `ApplicationActivity.Android.cs`, `UnoAppDelegate`).

## Spike: MAUI Essentials for #14 (2026-12-06)

`Microsoft.Maui.Essentials` 10.0.41 depends only on `Microsoft.Maui.Graphics` (plus AndroidX Activity/Browser/Security on
Android): no MAUI controls, handlers or hosting. A plain `PackageReference` in the iOS head is enough; no `UseMaui`, no
`UseMauiEssentials`, no init call.

iOS simulator (iPhone 17, iOS 26.5), `SIMCTL_CHILD_XSG_ESSENTIALS=1` (`App/EssentialsProbe.cs`), driven from WPF
buttons with no change to the SDK entry point:

| Probe | Result |
|---|---|
| `Permissions.RequestAsync<LocationWhenInUse>` | system alert shown over the LibreWPF surface; `Unknown -> Granted`. Needs the usage key in `Info.plist` (Essentials checks it and throws a clear `PermissionException`) |
| `Share.Default.RequestAsync` | `UIActivityViewController` sheet presented over the surface; returned after dismissal |
| `Launcher.Default.OpenAsync` | `true` |

Essentials finds the presenting view controller from the key window of our single `UIWindowScene`, so iOS needs no
forwarding.

Android needs `Platform.Init(activity, bundle)` in `OnCreate` and `Platform.OnRequestPermissionsResult` / `OnResume` /
`OnNewIntent` forwarded. LibreWPF.Sdk does this (LibreWPF `44a659eff`, not in a published package yet; the run used
the sample's patched private package folder) in the generated `LibreWpfActivity` when the project references
`Microsoft.Maui.Essentials` (target `_LibreWpfDetectMauiEssentials` defines `LIBREWPF_MAUI_ESSENTIALS`;
`LibreWpfUseMauiEssentials=true/false` overrides the detection). Android emulator (arm64, API 35), same probe
(`adb shell setprop debug.mono.env XSG_ESSENTIALS=1`):

| Probe | Result |
|---|---|
| Location permission | runtime permission dialog; `Denied -> Granted` (manifest entries from `Platforms/Android/Permissions.cs`) |
| Share text | system share sheet with the text; the back gesture closed the sheet, not the WPF window |
| Open URL | `true`; Chrome opened |

One emulator run showed an ANR during startup. A thread dump showed the app's main looper idle. Launcher and
system_server then reported ANRs too, and after an emulator restart the same build started in 2 s with no ANR. The cause was
host load, not the forwarding.

No fork is needed. Push and background work stay outside Essentials (#14).
