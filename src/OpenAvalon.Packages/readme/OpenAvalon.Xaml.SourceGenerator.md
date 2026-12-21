# OpenAvalon.Xaml.SourceGenerator

Compiles WPF XAML to C# or Visual Basic at build time. There is no BAML to load at run time, so an application can be
trimmed or published with NativeAOT.

## Get started

Do not reference this package directly: `OpenAvalon.Sdk` adds it when the property below is set.

```xml
<Project Sdk="OpenAvalon.Sdk/{VERSION}">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <UseWPF>true</UseWPF>
    <UseOpenAvalonXamlSourceGenerator>true</UseOpenAvalonXamlSourceGenerator>
  </PropertyGroup>
</Project>
```

## More

- [Samples](https://github.com/lextudio/openavalon/tree/main/samples)
- [Source and issues](https://github.com/lextudio/openavalon)

This is a preview release: use the same version of every `OpenAvalon.*` package. OpenAvalon is developed by LeXtudio and
built on WPF, Windows Forms, LibreWPF, LibreWinForms and ProGPU. It is not a Microsoft product. The licenses of those
projects are in the package's `notices` folder.
