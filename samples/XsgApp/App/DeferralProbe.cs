#if IOS || ANDROID
using LibreWPF.Hosting;

namespace XsgApp;

/// <summary>
/// XSG_DEFERRAL=&lt;seconds&gt; (iOS: SIMCTL_CHILD_XSG_DEFERRAL=5; Android: adb shell setprop debug.mono.env XSG_DEFERRAL=5):
/// when the app leaves the screen it takes a background deferral and "saves" asynchronously for that many seconds
/// (Task.Delay, whose continuation runs on the WPF dispatcher), then completes it. A number past the platform's background
/// time (iOS gives about 30 s) shows the expiration: the deferral's token is cancelled first. Each step is logged with the
/// seconds since the app left the screen, also to Documents/xsg-events.log (a device run without a console).
/// </summary>
internal static class DeferralProbe
{
    public static void Attach(double seconds)
    {
        AppLifecycle.EnteredBackground += async (_, e) =>
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            using BackgroundDeferral deferral = e.GetDeferral();
            App.LogEvent($"deferral taken deadline={Remaining(deferral)} saving {seconds}s");
            try
            {
                // iOS reports the deadline once the app is fully in the background.
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(1, seconds)), deferral.ExpiringToken);
                App.LogEvent($"deferral after {started.Elapsed.TotalSeconds:0.0}s deadline={Remaining(deferral)}");
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, seconds - 1)), deferral.ExpiringToken);
                App.LogEvent($"deferral saved after {started.Elapsed.TotalSeconds:0.0}s on dispatcher={System.Windows.Threading.Dispatcher.CurrentDispatcher.CheckAccess()}");
            }
            catch (OperationCanceledException)
            {
                App.LogEvent($"deferral expiring after {started.Elapsed.TotalSeconds:0.0}s");
            }
        };
        static string Remaining(BackgroundDeferral deferral) =>
            deferral.Deadline is { } d ? $"{(d - DateTimeOffset.UtcNow).TotalSeconds:0.0}s" : "none";
        AppLifecycle.LeavingBackground += (_, _) => App.LogEvent("deferral probe: back on screen");
    }
}
#endif
