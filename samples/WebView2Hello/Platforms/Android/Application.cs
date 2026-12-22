// The web server of the checks is on this device and speaks plain HTTP, which Android refuses otherwise.
[assembly: Android.App.Application(UsesCleartextTraffic = true)]
[assembly: Android.App.UsesPermission(Android.Manifest.Permission.Internet)]
