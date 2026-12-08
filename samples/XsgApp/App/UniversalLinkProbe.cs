#if IOS
using Foundation;
using ObjCRuntime;
using UIKit;

namespace XsgApp;

/// <summary>
/// XSG_UNIVERSALLINK=1 (iOS: SIMCTL_CHILD_XSG_UNIVERSALLINK=1): three seconds in, hands the scene delegate a web browsing
/// activity through its Objective-C selector (scene:continueUserActivity:), as UIKit does for a universal link to a domain
/// the app's associated-domains entitlement names. The sample has no such domain, so this checks LibreWPF.Sdk's delivery
/// (the link should arrive as AppLifecycle.UriActivated), not iOS's domain verification.
/// </summary>
internal static class UniversalLinkProbe
{
    public static void Schedule()
    {
        CoreFoundation.DispatchQueue.MainQueue.DispatchAfter(
            new CoreFoundation.DispatchTime(CoreFoundation.DispatchTime.Now, TimeSpan.FromSeconds(3)), Deliver);
    }

    private static void Deliver()
    {
        foreach (UIScene scene in UIApplication.SharedApplication.ConnectedScenes)
        {
            if (scene.Delegate is not NSObject sceneDelegate) continue;
            var activity = new NSUserActivity(NSUserActivityType.BrowsingWeb)
            {
                WebPageUrl = new NSUrl("https://example.com/xsg/page?id=42"),
            };
            var selector = new Selector("scene:continueUserActivity:");
            bool responds = sceneDelegate.RespondsToSelector(selector);
            Console.WriteLine($"[Xsg] universal link probe: delegate responds={responds}");
            if (responds) sceneDelegate.PerformSelector(selector, scene, activity);
            return;
        }
    }
}
#endif
