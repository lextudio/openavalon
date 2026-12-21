# OpenAvalon.Sdk

The project SDK of OpenAvalon: build WPF and Windows Forms applications for Windows and Linux (x64 and arm64) and macOS
(Apple silicon) with .NET 10. This is the only package a project names; it adds the others that the project needs.

## Get started

```xml
<Project Sdk="OpenAvalon.Sdk/{VERSION}">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <UseWPF>true</UseWPF>
  </PropertyGroup>
</Project>
```

Then write `App.xaml`, windows and controls as in any WPF project, and use `dotnet run`.

| Property | Effect |
|---|---|
| `UseWPF` | WPF. On by default; set it to `false` for a Windows Forms-only application. |
| `UseWindowsForms` | Windows Forms, and `WindowsFormsHost` when WPF is on too. |
| `UseOpenAvalonXamlSourceGenerator` | Compiles XAML to C# or Visual Basic at build time instead of BAML. NativeAOT needs it. |

The target frameworks `net10.0-ios`, `net10.0-android` and `net11.0-browser` build a WPF application for iOS, Android and
WebAssembly; they need the matching .NET workloads. See the
[PhoneHello sample](https://github.com/lextudio/openavalon/tree/main/samples/PhoneHello).

## More

- [Samples](https://github.com/lextudio/openavalon/tree/main/samples)
- [Source and issues](https://github.com/lextudio/openavalon)

This is a preview release: use the same version of every `OpenAvalon.*` package. OpenAvalon is developed by LeXtudio and
built on WPF, Windows Forms, LibreWPF, LibreWinForms and ProGPU. It is not a Microsoft product. The licenses of those
projects are in the package's `notices` folder.
