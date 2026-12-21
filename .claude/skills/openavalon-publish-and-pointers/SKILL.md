---
name: openavalon-publish-and-pointers
description: Use before pushing or bumping any submodule pointer in openavalon (LibreWPF, LibreWinForms, ProGPU), before anything that touches LibreWPF, dist.local.sh, .gitmodules or the publish workflow, and when a publish run is queued or running. Covers the 1.5-2 hour serialised publish workflow, the ProGPU/LibreWinForms/LibreWPF pointer chain and its same-commit rule, the openavalon branch of every fork, tools/preflight-publish.sh, and the required push order.
---

# openavalon: publish discipline and the pointer chain

Never start or trigger publish runs yourself (they take 1.5-2 hours and queue), and never push on your own:
pushing needs the user's explicit instruction. When the user does push, the order for a chain change is
ProGPU, then LibreWinForms (nested ProGPU pin), then LibreWPF (both pins), then openavalon (LibreWPF pointer).

## Publishing: one run at a time

`publish-librewpf-github-packages.yml` triggers on every push that touches `LibreWPF`,
`dist.local.sh`, `.gitmodules` or the workflow itself, and it is serialised with
`cancel-in-progress: false`: a second run **queues** behind the first instead of superseding
it. It takes 1.5-2 hours, so two submodule bumps half an hour apart start two full runs, the
older one publishes OpenAvalon packages from the superseded pointers first, and the newest bits reach the feed only after
both have finished.

Bump `LibreWPF` only when the previous publish run has completed. If a stale run is already
queued or running, cancel it by hand - safely while its "Windows, Linux, and macOS package
closure" job is still in the build/verify steps, because nothing is deleted or uploaded before
the last job's "Publish the OpenAvalon packages to GitHub Packages" step (the closure itself is
built and checked but no longer published), and the superseding run republishes them anyway:

```bash
gh run list --repo lextudio/openavalon --workflow publish-librewpf-github-packages.yml --limit 5
gh run cancel <stale-run-id> --repo lextudio/openavalon
```

## Before pushing a pointer bump: run the preflight

The pointers form a chain, and one rule across it is enforced only late in the publish run:

```text
openavalon -> LibreWPF -> external/ProGPU
                       -> external/LibreWinForms -> external/ProGPU   (its own nested pin)
```

LibreWinForms's nested `external/ProGPU` and LibreWPF's `external/ProGPU` must be **the same
commit** (`LibreWPF/eng/progpu-wpf-canonical-winforms-integration.sh`, "LibreWinForms pins ProGPU X,
but LibreWPF has Y"). That gate runs at the end of the macOS closure job, after about 70 minutes of
native staging, so a mismatch costs a full run and publishes nothing. Run 42720059364 (2026-11-09)
failed exactly this way after a ProGPU bump moved only LibreWPF's pin.

So a ProGPU change goes up the chain one repository at a time, each pushed before the next points at it
(every repository has its own review and commit):

1. ProGPU: commit on `lextudio/ProGPU` branch `openavalon`.
2. LibreWinForms: bump its `external/ProGPU` on `lextudio/librewinforms` branch `openavalon`.
3. LibreWPF: bump `external/ProGPU` **and** `external/LibreWinForms` (and `external/PrintingTools` when it moves) on
   `lextudio/LibreWPF` branch `openavalon`.
4. openavalon: bump `LibreWPF` on `main`.

Every fork publishes only from its `openavalon` branch, and every `.gitmodules` in the chain tracks
`branch = openavalon`. Do not pin a commit that lives only on a topic, rebase or upstream-PR branch: such
branches get rewritten or deleted, and the preflight rejects a pin that is not on `origin/openavalon` of its
repository. `main` and the `upstream` remotes only bring upstream changes in: merge or rebase them onto
`openavalon` first (a rewrite of `openavalon` needs the user's approval and an `archive/...` tag of the old tip,
as `archive/openavalon-pre-preview70` in ProGPU).

Before the push in step 4, and after committing it, run

```bash
./tools/preflight-publish.sh
```

It reads the pointers committed at `HEAD` of each repository (what CI would check out), prints the chain
and fails with the fix when the two ProGPU pins differ or a pinned commit is not in the checkout (not
pushed). It also validates ProGPU's `eng/progpu-package-list.sh` (the parallel id/project arrays) by
sourcing it. The workflow's first job, `preflight`, runs the same script and every other job
`needs:` it, so a bad pointer now fails in about a minute; do not rely on that to save you the push, a
failed run still occupies the serialised queue.

Rules that follow from the incident:

- **Reproduce a gate locally before pushing something that starts a 1.5-2 hour run.** Read the gate's own
  comparison (the script named in the error) and run it, instead of inferring the rule.
- **A change to the workflow file starts a publish run too** (it is in the trigger paths). Push the
  workflow/preflight change together with the pointer bump, never ahead of it, or the first run uses the
  old pointers and fails again.
- Put any new cross-repository invariant into `tools/preflight-publish.sh`, not only into a late script.
