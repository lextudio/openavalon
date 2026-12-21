# OpenAvalon.Browser

What an OpenAvalon WPF application needs in the browser: WebGPU, the rendering engine for .NET WebAssembly and the page
that hosts the application.

## Get started

Do not reference this package directly: `OpenAvalon.Sdk` adds it for a browser target framework. The build needs the .NET
`wasm-tools` workload, and the browser must support WebGPU.

```xml
<Project Sdk="OpenAvalon.Sdk/{VERSION}">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0-browser</TargetFramework>
    <UseWPF>true</UseWPF>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="LeXtudio.Fonts.Inter" Version="4.1.0" />
  </ItemGroup>
</Project>
```

A browser has no system fonts, and this package brings none: reference a font package such as `LeXtudio.Fonts.Inter`, or add
your own files as `<OpenAvalonFont Include="Fonts/Brand.ttf" />`. The SDK serves them with the page and registers them at
startup.

The [PhoneHello sample](https://github.com/lextudio/openavalon/tree/main/samples/PhoneHello) shows a complete project.

## More

- [Samples](https://github.com/lextudio/openavalon/tree/main/samples)
- [Source and issues](https://github.com/lextudio/openavalon)

This is a preview release: use the same version of every `OpenAvalon.*` package. OpenAvalon is developed by LeXtudio and
built on WPF, Windows Forms, LibreWPF, LibreWinForms and ProGPU. It is not a Microsoft product. The licenses of those
projects are in the package's `notices` folder.
