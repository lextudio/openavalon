# Contributing to OpenAvalon

OpenAvalon is a distribution: it combines LibreWPF, LibreWinForms and ProGPU, adds some changes of its own, and publishes
matching packages. Most of the code comes from the upstream projects, so most changes belong there.

## Upstream first

**Send your change to the upstream project whenever you can.** Every user of that project then benefits, and OpenAvalon gets
the change when it takes over a newer upstream version. Only a problem that is specific to OpenAvalon belongs here.

| The problem is in | Contribute to |
| --- | --- |
| WPF: controls, layout, text, XAML, windows | [wieslawsoltes/LibreWPF](https://github.com/wieslawsoltes/LibreWPF) |
| Windows Forms, also when hosted in WPF | [wieslawsoltes/LibreWinForms](https://github.com/wieslawsoltes/LibreWinForms) |
| Rendering, the graphics backends and the native window layer | [wieslawsoltes/ProGPU](https://github.com/wieslawsoltes/ProGPU) |
| OpenAvalon only (see below) | This repository; issues go to [lextudio/OpenDevelop](https://github.com/lextudio/OpenDevelop/issues/new/choose) |

These problems are specific to OpenAvalon:

- the packages themselves: missing files, wrong versions, or packages that do not match each other;
- features that upstream does not have, such as the XAML source generator and the NativeAOT support;
- a bug that our own changes cause and that the upstream source does not have;
- the scripts, samples and documents in this repository.

## Find out where a problem belongs

1. Reproduce it in a small WPF or Windows Forms application. If it needs OpenDevelop to happen, report it to
   [OpenDevelop](https://github.com/lextudio/OpenDevelop/issues/new/choose).
2. Check whether the upstream source has the same problem. If it does, report or fix it upstream.
3. If it does not, or if you cannot tell, open an issue in
   [OpenDevelop](https://github.com/lextudio/OpenDevelop/issues/new/choose).

This repository does not take issues. OpenAvalon is treated as part of OpenDevelop, so its issues are kept there too.

Name the package version, the operating system and its architecture, and attach the small application.

## Pull requests

- **To an upstream project:** start from the upstream branch, not from the `openavalon` branch of our forks, and follow the
  contribution guide of that project. Its maintainers decide whether to accept the change.
- **To the framework source in OpenAvalon:** open the pull request against the `openavalon` branch of
  [lextudio/LibreWPF](https://github.com/lextudio/LibreWPF),
  [lextudio/LibreWinForms](https://github.com/lextudio/LibreWinForms) or
  [lextudio/ProGPU](https://github.com/lextudio/ProGPU), and say why it cannot go upstream.
- **To packaging, scripts, samples and documents:** open the pull request against `main` here. Read [AGENTS.md](AGENTS.md)
  first if you change versions, native inputs, submodule pins or the publishing workflow.

If you need a fix before upstream has accepted it, open an issue here with a link to the upstream issue or pull request. We
can consider carrying the fix in OpenAvalon for the time being.
