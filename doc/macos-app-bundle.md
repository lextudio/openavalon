# A macOS application bundle from `dotnet publish`

On a Mac, a desktop program on `OpenAvalon.Sdk` can be published as an application bundle:

```bash
dotnet publish -c Release -r osx-arm64 -p:PackageFormat=app
```

The result is `<AssemblyName>.app` in the publish folder, with the .NET runtime inside, signed. Use `osx-x64` for Intel.
Without `PackageFormat=app` nothing changes. Other systems cannot make the bundle, because it needs Apple's `codesign`.

## Properties

| Property | Meaning | Default |
|---|---|---|
| `ApplicationId` | bundle identifier; set it before you give the program to others | `AssemblyName` |
| `ApplicationTitle` | name that macOS shows | `AssemblyName` |
| `ApplicationDisplayVersion` | version for people | `Version` without its prerelease label |
| `ApplicationVersion` | build number | the display version |
| `MacOSMinimumSystemVersion` | oldest macOS | `14.0` |
| `MacOSInfoPlist` | your `Info.plist`; its keys win over the generated ones | `Platforms/macOS/Info.plist`, if it exists |
| `MacOSEntitlements` | your entitlements; they replace the default ones | `Platforms/macOS/Entitlements.plist`, if it exists, else the two .NET needs: `allow-jit` and `allow-unsigned-executable-memory` |
| `MacOSAppIcon` | icon, an `.icns` file | `Platforms/macOS/AppIcon.icns`, if it exists |
| `CodesignKey` | signing identity, such as `Developer ID Application: ...` | ad hoc: runs on your own Mac, others see Gatekeeper's warning |

With a `CodesignKey` the signature uses the hardened runtime and a timestamp, as notarization asks. The SDK makes no disk
image and does not notarize.

## Your own files and steps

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
