# OpenAvalon packaging notes

## How consumers get these packages

GitHub Actions publishes only the `OpenAvalon.*` packages (`OpenAvalon.Sdk` and what it references) to lextudio GitHub
Packages, at `12.0.0-preview.<run>` (`publish-librewpf-github-packages.yml`, triggered by a push that touches `LibreWPF`,
`dist.local.sh`, `.gitmodules`, `src/**` (OpenAvalon), the `tools/` scripts it runs, or the workflow). The
workflow stages ProGPU's native payloads on every platform and runs LibreWinForms' lifecycle tests; the native
payloads, those for Android (built on Linux) and iOS included, reach `pack-openavalon`
as workflow artifacts, it packs `ProGPU.Backend.Native` itself, and every managed `OpenAvalon.*` assembly is compiled there from the pinned sources. `check-openavalon-windows`
and `check-openavalon-linux` then open sample windows from the new packages (x64 and arm64; Linux also runs Windows Forms, on Wayland and X11), `check-openavalon-android` builds the phone sample for Android in Release, and only after that,
and after LibreWinForms' tests, `publish-openavalon` pushes them. ProGPU's native tests and benchmarks on Windows run in
`qualify-progpu-native.yml` and hold nothing back: look at that run after a publish that changed ProGPU's native sources. The unit tests of LibreWPF, dotnet/wpf and ProGPU run in `test-linux.yml` (`tools/test-linux.sh`), also beside the publish; a failing test counts only if `tools/linux-known-failures/` does not name it. The old
LibreWinForms closure jobs were removed on 2026-12-21: they took about 47 minutes of the critical path for packages
nothing publishes. Since 2026-12-25 all native payloads and the WebAssembly engine are cached by the
hash of the files they are built from (`tools/progpu-native-inputs.sh`; a ProGPU change to C# only reuses them), and the compatibility assemblies and the WebAssembly engine
build in their own jobs, so a push that leaves those files alone mostly waits for the compatibility build and the packing. Consumers download the OpenAvalon packages; nobody compiles them locally to use them.

- **Use the published packages.** Consumers build with `Sdk="OpenAvalon.Sdk/<version>"`. OpenDevelop's `sync-openavalon-feed.ps1` downloads the versions it
  pins, with the GitHub CLI's credential (`gh auth refresh -h github.com -s read:packages`), into its
  project-local feed `OpenDevelop/artifacts/openavalon-feed`. CI restores the same packages with its
  own token. A new LibreWPF reaches OpenDevelop when its pins move to a published version.
- **Try a change before publishing.** Build only the assembly you changed and replace it in the
  consumer: `./dev-overlay.sh` (the consumer's `bin`) or `./dev-patch-feed.sh` (the package inside
  OpenDevelop's feed). Both are described in the `librewpf-dist-lanes` skill under "Incremental runs and
  the inner loop".
- **Ship it.** Commit here through the review flow. Pushing starts the publish workflow, so push only when the
  user explicitly instructs it; see the `openavalon-publish-and-pointers` skill ("Publishing: one run at a time").

The `librewpf-dist-lanes` skill documents `dist.local.sh` and the packing rules it enforces. It is what the
publish workflow runs on each platform. Run it on a workstation only to reproduce or debug that workflow;
its `artifacts/local-feed` is not how OpenDevelop gets packages any more.

## Rules that always apply

- Do not start publish runs, do not push (only when the user explicitly instructs it), do not bump a pointer to an unpushed commit (the publish preflight
  then fails on a missing commit). A change to `LibreWPF`, `dist.local.sh`, `.gitmodules`, `src/**` or
  the publish workflow starts a publish run once pushed (15 to 45 minutes).
- Pointer chain `openavalon -> LibreWPF -> external/ProGPU` and `external/LibreWinForms -> its nested external/ProGPU`:
  the two ProGPU pins must be the same commit. Run `./tools/preflight-publish.sh` before pushing a bump.
- Every fork (ProGPU, LibreWinForms, LibreWPF, PrintingTools, all under lextudio) syncs and publishes only from its
  `openavalon` branch; every pinned commit must be on that branch, and the preflight enforces it. `main` and the
  `upstream` remotes are only for pulling upstream changes in; LibreWPF/LibreWinForms are maintained here, not
  through upstream PR branches. ProGPU's pre-preview.70 `openavalon` tip is kept as tag `archive/openavalon-pre-preview70`, its pre-preview.72 tip as `archive/openavalon-pre-preview72`; the pre-preview.73 tips of ProGPU, LibreWinForms and LibreWPF as `archive/openavalon-pre-preview73`.
- Use `/usr/local/share/dotnet`, never Homebrew dotnet. Commit only through the review flow
  (skill `commit-review-flow`).
- Never delete the global NuGet cache to "fix" a restore/build mismatch; first verify the local source, package
  versions, nested-repository commits and architecture-specific feeds.

## ProGPU fork patches and upstream (wieslawsoltes/ProGPU)

Before proposing a fork patch upstream: read the upstream issue history for it, rebuild and test it on a branch
cut from `upstream/main` (never from `openavalon`), and follow upstream's `CONTRIBUTING.md`, which requires a fix
to land in the C++, Rust and C# implementations together. Push pull-request branches to `lextudio/ProGPU` (the user wants every upstream PR created from the lextudio org, not from lextm).

These fork commits were examined on 2026-12-08 and are **not** to be sent as pull requests:

| Fork commit | Why there is no pull request | Correct handling |
|---|---|---|
| `4bc96e3dd` relax the Cocoa popup `styleMask` identity check | The maintainer closed wieslawsoltes/ProGPU#401: the guard must stay strict; LibreWPF's `ApplySquareCorners` was clearing the nonactivating-panel bit. | Root cause is fixed in LibreWPF `b99c00f0a`. The strict check is back in the fork (ProGPU `31242ec0f`). |
| `ede91f90e` keep rendering when `PathAtlas` cannot hold the live path set | Upstream fails on purpose: its tests assert the exception (`CompositorFailsExplicitlyWhenSingleArbitraryPathExceedsAtlas` and two `ResetForRenderRetry` cases), and the patch rewrites them. | Keep it in the fork as a safety net; a WPF host must not die on atlas pressure. The limit that was hit was ours: LibreWPF's `WpfPortableNativePopupHost` created its compositor with `PathAtlasSize = 1024` (default 4096), and a drop-down showing 15 rows of a 330x60 vector shape at scale 2 overflowed it. LibreWPF `8aa7a9823` uses the compositor default. No upstream issue or pull request (decided 2026-12-08): reconsider only if a real case overflows the default 4096. |
| `254f1ca2f` compile the private EDIT ICU as UTF-8 under MSVC | Only an MSVC build of the ICU target needs it. Upstream and `dist.local.sh` build that target with ClangCL; the MSVC compatibility job builds without ICU. | Dead in every lane we run, and removed (ProGPU `31242ec0f`). |

Sent on 2026-12-08, one fix each: wieslawsoltes/ProGPU#533, #534, #535 and #536. A fork commit whose pull
request merges drops out at the next upstream sync.

## Skills (loaded on demand, in `.claude/skills/`)

Read the matching skill file by path before touching the area below if your client does not load skills
automatically (`.claude/skills/<name>/SKILL.md`).

- `openavalon-publish-and-pointers`: publish workflow discipline, pointer chain, preflight, push order.
- `librewpf-dist-lanes`: `dist.local.sh` lanes (Windows/macOS), shared preparation, incremental receipts, packing
  invariants, dual-architecture canonical WinForms feeds, verification and common failures.
