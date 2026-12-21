# OpenAvalon.WindowsFormsIntegration

`WindowsFormsHost` and `ElementHost`: Windows Forms controls in OpenAvalon WPF windows, and WPF elements in Windows Forms.

## Get started

Do not reference this package directly: `OpenAvalon.Sdk` adds it when a project uses both frameworks.

```xml
<Project Sdk="OpenAvalon.Sdk/{VERSION}">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <UseWPF>true</UseWPF>
    <UseWindowsForms>true</UseWindowsForms>
  </PropertyGroup>
</Project>
```

## More

- [Samples](https://github.com/lextudio/openavalon/tree/main/samples)
- [Source and issues](https://github.com/lextudio/openavalon)

This is a preview release: use the same version of every `OpenAvalon.*` package. OpenAvalon is developed by LeXtudio and
built on WPF, Windows Forms, LibreWPF, LibreWinForms and ProGPU. It is not a Microsoft product. The licenses of those
projects are in the package's `notices` folder.
