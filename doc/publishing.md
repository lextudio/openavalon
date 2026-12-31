# Publishing a program

Every result comes from one `dotnet publish`. The properties can also stand in the project file.

| For | Command | Made on | Result |
|---|---|---|---|
| macOS | `dotnet publish -c Release -r osx-arm64 -p:PackageFormat=app` | macOS | `.app` |
| Windows | `dotnet publish -c Release -r win-x64 -p:PackageFormat=msix` | Windows | `.msix` |
| Linux (Debian, Ubuntu) | `dotnet publish -c Release -r linux-x64 -p:PackageFormat=deb` | Linux, macOS | `.deb` |
| Android | `dotnet publish -c Release -f net10.0-android` | any | `.aab` and `.apk` |
| Browser | `dotnet publish -c Release -f net11.0-browser` | any | a folder for a web server |

`PackageFormat` is for desktop programs. The packages carry the .NET runtime, so users need not install it. Without
`PackageFormat` a publish is what it always was.

These properties describe the program in every format:

| Property | Meaning | Default |
|---|---|---|
| `ApplicationId` | identifier; set it before you give the program to others | `AssemblyName` |
| `ApplicationTitle` | name that the system shows | `AssemblyName` |
| `Version` | version; `ApplicationDisplayVersion` sets it if the project has no `Version` | `1.0.0` |

An IDE can ask what the SDK supports: `dotnet msbuild -getProperty:SupportsMacOSAppBundle` (also `SupportsMsixPackage`,
`SupportsDebPackage`). With the arguments of the publish, `-getProperty:PublishedPackagePath` gives the path of the result,
for `app`, `msix` and `deb` alike.

## A faster start on the desktop: `PublishReadyToRun`

```bash
dotnet publish -c Release -r win-x64 -p:PublishReadyToRun=true
```

OpenAvalon's assemblies hold no precompiled code, so .NET compiles thousands of their methods at each start. This property of the
.NET SDK precompiles them, and those of your program, when you publish. It can stand in the project file: only a publish uses it.
On a small WPF program on Windows the time to the first content went from about 2.0 to 1.1 seconds. OpenAvalon's assemblies grow
from about 35 to 85 MB. It needs `-r`, works for Windows, macOS and Linux, and goes together with `PackageFormat`.

## macOS: `PackageFormat=app`

```bash
dotnet publish -c Release -r osx-arm64 -p:PackageFormat=app
```

The result is `<AssemblyName>.app` in the publish folder, signed. Use `osx-x64` for Intel. Other systems cannot make the
bundle, because it needs Apple's `codesign`.

| Property | Meaning | Default |
|---|---|---|
| `ApplicationDisplayVersion` | version for people | `Version` without its prerelease label |
| `ApplicationVersion` | build number | the display version |
| `MacOSMinimumSystemVersion` | oldest macOS | `14.0` |
| `MacOSInfoPlist` | your `Info.plist`; its keys win over the generated ones | `Platforms/macOS/Info.plist`, if it exists |
| `MacOSEntitlements` | your entitlements; they replace the default ones | `Platforms/macOS/Entitlements.plist`, if it exists, else the two .NET needs: `allow-jit` and `allow-unsigned-executable-memory` |
| `MacOSAppIcon` | icon, an `.icns` file | `Platforms/macOS/AppIcon.icns`, if it exists |
| `CodesignKey` | signing identity, such as `Developer ID Application: ...` | ad hoc: runs on your own Mac, others see Gatekeeper's warning |

With a `CodesignKey` the signature uses the hardened runtime and a timestamp, as notarization asks. The SDK makes no disk
image and does not notarize.

`MacOSBundleFile` adds a file. `AfterMacOSAppBundle` runs when the bundle is complete and before it is signed, so a target
of your own can still change it:

```xml
<ItemGroup>
  <MacOSBundleFile Include="Help/index.html" BundlePath="Contents/Resources/Help/index.html" />
</ItemGroup>

<Target Name="AddLicense" AfterTargets="AfterMacOSAppBundle">
  <Copy SourceFiles="LICENSE" DestinationFolder="$(AppBundlePath)/Contents/Resources" />
</Target>
```

A framework or a helper application that you add this way has to be signed already.

## Windows: `PackageFormat=msix`

```bash
dotnet publish -c Release -r win-x64 -p:PackageFormat=msix
```

The result is `<AssemblyName>.msix` in the publish folder. Use `win-arm64` for Windows on Arm. Microsoft's `makeappx` and
`signtool` come with the NuGet package `Microsoft.Windows.SDK.BuildTools`, which the restore downloads.

| Property | Meaning | Default |
|---|---|---|
| `MsixPublisher` | publisher; exactly the subject of the certificate, or what the Microsoft Store gave you | `CN=<AssemblyName>` |
| `MsixPublisherDisplayName` | publisher's name for people | `Company` |
| `MsixPackageName` | identity of the package; the Store gives you one | `ApplicationId` |
| `MsixVersion` | four numbers, the last one 0 for the Store | `Version` without its prerelease label, and `.0` |
| `MsixMinimumWindowsVersion` | oldest Windows | `10.0.17763.0` |
| `MsixLogo` | picture for the Start menu, a square `.png` | `Platforms/Windows/AppIcon.png`, if it exists, else a plain window |
| `MsixManifest` | your own manifest; it can use the `$names$` of the SDK's | `Platforms/Windows/AppxManifest.xml`, if it exists |
| `PackageCertificateThumbprint` | certificate in the user's store that signs the package | none: not signed |
| `PackageCertificateKeyFile`, `PackageCertificatePassword` | the same from a `.pfx` file; give the password as an environment variable of that name | none |
| `AppxPackageSigningTimestampServerUrl` | time stamp server; without a time stamp the signature ends with the certificate | none |

The Microsoft Store signs the package itself. Everywhere else Windows installs only a package whose certificate it trusts.

`MsixFile` adds a file at its `PackagePath`. A target with `AfterTargets="AfterMsixAssemble"` can change the content in
`$(MsixRootPath)` before it is packed.

## Linux: `PackageFormat=deb`

```bash
dotnet publish -c Release -r linux-x64 -p:PackageFormat=deb
```

The result is `<name>_<version>_<architecture>.deb` in the publish folder. Use `linux-arm64` for Arm. The program goes to
`/usr/lib/<name>`, a command `<name>` to `/usr/bin`, and an entry to the menu.

| Property | Meaning | Default |
|---|---|---|
| `DebPackageName` | name of the package and of the command | `AssemblyName` in lower case |
| `DebMaintainer` | `Name <address>` | `Authors`, with a warning |
| `DebVersion` | version | `Version`, with `~` before the prerelease label, as Debian sorts it |
| `DebDepends` | packages the program needs; replaces the list | what .NET and OpenAvalon need on Debian 12, Ubuntu 22.04 and later |
| `DebSection`, `DebCategories` | section of the package, categories in the menu | `misc`, `Utility;` |
| `DebIcon` | icon, `.png` or `.svg` | `Platforms/Linux/AppIcon.png` or `.svg`, if it exists, else the largest PNG picture of `ApplicationIcon` |
| `DebDesktopFile` | your own menu entry | `Platforms/Linux/App.desktop`, if it exists |

`DebFile` adds a file at its `PackagePath`, such as `usr/share/doc/name/README`. A target with
`AfterTargets="AfterDebAssemble"` can change the content in `$(DebRootPath)` before it is packed.

## Android

Google Play takes the `-Signed.aab`; the `-Signed.apk` is for direct installation, and `-p:AndroidPackageFormat=apk` makes
only that. Without a
key of your own the result is signed with a debug key and no store takes it:

```bash
dotnet publish -c Release -f net10.0-android -p:AndroidKeyStore=true -p:AndroidSigningKeyStore=/path/release.keystore \
  -p:AndroidSigningKeyAlias=release -p:AndroidSigningStorePass=env:STORE_PASS -p:AndroidSigningKeyPass=env:KEY_PASS
```

`env:NAME` takes the password from an environment variable and keeps it out of the command line. Keep a copy of the key
store: without it you cannot update a program that users installed.

## Browser

The page is the folder `wwwroot` in the publish output. Copy it to any web server; it needs no .NET there.
