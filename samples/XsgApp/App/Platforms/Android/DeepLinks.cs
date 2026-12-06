// xsg:// links open the app (AppLifecycle.LaunchUri on a cold start, AppLifecycle.UriActivated while it runs). LibreWPF.Sdk
// generates the activity as a partial class, so the app adds its intent filters to it here.
namespace LibreWPF.Hosting;

[Android.App.IntentFilter(new[] { Android.Content.Intent.ActionView },
    Categories = new[] { Android.Content.Intent.CategoryDefault, Android.Content.Intent.CategoryBrowsable },
    DataScheme = "xsg")]
internal sealed partial class LibreWpfActivity
{
}
