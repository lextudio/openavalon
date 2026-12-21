# OpenAvalon.iOS

The native libraries that an OpenAvalon WPF application needs on iOS: the rendering engine and the Dawn WebGPU provider,
for devices and the Apple-silicon simulator.

## Get started

Do not reference this package directly: `OpenAvalon.Sdk` adds it for an iOS target framework. The build needs macOS, Xcode
and the .NET `ios` workload.

```xml
<Project Sdk="OpenAvalon.Sdk/{VERSION}">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0-ios</TargetFramework>
    <UseWPF>true</UseWPF>
  </PropertyGroup>
</Project>
```

The [PhoneHello sample](https://github.com/lextudio/openavalon/tree/main/samples/PhoneHello) shows a complete project.

## More

- [Samples](https://github.com/lextudio/openavalon/tree/main/samples)
- [Source and issues](https://github.com/lextudio/openavalon)

This is a preview release: use the same version of every `OpenAvalon.*` package. OpenAvalon is developed by LeXtudio and
built on WPF, Windows Forms, LibreWPF, LibreWinForms and ProGPU. It is not a Microsoft product. The licenses of those
projects are in the package's `notices` folder.
