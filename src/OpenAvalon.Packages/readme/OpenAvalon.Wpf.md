# OpenAvalon.Wpf

Windows Presentation Foundation for Windows, macOS and Linux, on the OpenAvalon runtime: XAML, controls, layout, styles
and data binding with the WPF programming model.

## Get started

Do not reference this package directly: `OpenAvalon.Sdk` adds it.

```xml
<Project Sdk="OpenAvalon.Sdk/{VERSION}">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <UseWPF>true</UseWPF>
  </PropertyGroup>
</Project>
```

## WebView2

The `Microsoft.Web.WebView2.Wpf.WebView2` control is in the assembly `OpenAvalon.Web.WebView2.Wpf` of this package. It shows
pages with the web view of the system on macOS, iOS and Android; on Windows use Microsoft's package. See
[what works](https://github.com/lextudio/openavalon/blob/main/doc/webview2.md).

## More

- [Samples](https://github.com/lextudio/openavalon/tree/main/samples)
- [Source and issues](https://github.com/lextudio/openavalon)

This is a preview release: use the same version of every `OpenAvalon.*` package. OpenAvalon is developed by LeXtudio and
built on WPF, Windows Forms, LibreWPF, LibreWinForms and ProGPU. It is not a Microsoft product. The licenses of those
projects are in the package's `notices` folder.
