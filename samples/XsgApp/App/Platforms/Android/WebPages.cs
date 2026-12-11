#if DEBUG
// Android refuses http: pages unless the application allows them. XSG_WEB=check:<address> (WebProbe.cs) uses a local server.
[assembly: Android.App.Application(UsesCleartextTraffic = true)]
#endif
