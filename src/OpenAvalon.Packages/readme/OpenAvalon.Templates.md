# OpenAvalon.Templates

Project templates for [OpenAvalon](https://github.com/lextudio/openavalon): WPF and Windows Forms applications that build
and run on Windows, macOS and Linux.

```bash
dotnet new install OpenAvalon.Templates::{VERSION}
dotnet new openavalon.wpf -o MyApp
cd MyApp
dotnet run
```

| Template | Command | Languages |
|---|---|---|
| WPF application | `dotnet new openavalon.wpf` | C#, Visual Basic, F# |
| Windows Forms application | `dotnet new openavalon.winforms` | C#, Visual Basic, F# |

Add `-lang VB` or `-lang F#` for the other languages, and `-f net11.0` for .NET 11.

A new project uses the SDK of the same version, `<Project Sdk="OpenAvalon.Sdk/{VERSION}">`. The projects are ordinary WPF
and Windows Forms projects otherwise.

- [Samples](https://github.com/lextudio/openavalon/tree/main/samples)
- [Source and issues](https://github.com/lextudio/openavalon)

This is a preview release. OpenAvalon is developed by LeXtudio and built on WPF, Windows Forms, LibreWPF, LibreWinForms and
ProGPU. It is not a Microsoft product. The licenses of those projects are in the package's `notices` folder.
