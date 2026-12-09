#if IOS || ANDROID
using System.ComponentModel;
using System.Windows;
using LibreWPF.Hosting;

namespace XsgApp;

/// <summary>
/// Logs what LibreWPF.Sdk reports through <see cref="PlatformInsets"/> (safe area, keyboard) and the size left to the
/// window's content. XSG_KEYBOARD=1 (iOS: SIMCTL_CHILD_XSG_KEYBOARD=1; Android: adb shell setprop debug.mono.env
/// XSG_KEYBOARD=1) shows the soft keyboard for four seconds through a hidden native text field, so the keyboard inset can
/// be checked without a focused WPF text box (XSG_TEXT=1 raises it from WPF text boxes).
/// </summary>
internal static class InsetsProbe
{
    public static void Attach(Window window)
    {
        DependencyPropertyDescriptor.FromProperty(PlatformInsets.SafeAreaInsetsProperty, typeof(Window))
            .AddValueChanged(window, (_, _) => Console.WriteLine($"[Xsg] SafeAreaInsets={PlatformInsets.GetSafeAreaInsets(window)}"));
        DependencyPropertyDescriptor.FromProperty(PlatformInsets.InputPaneOccludedRectProperty, typeof(Window))
            .AddValueChanged(window, (_, _) => Console.WriteLine($"[Xsg] InputPaneOccludedRect={PlatformInsets.GetInputPaneOccludedRect(window)}"));
        if (window.Content is FrameworkElement content)
            content.SizeChanged += (_, e) => Console.WriteLine($"[Xsg] content={e.NewSize.Width:0}x{e.NewSize.Height:0}");

        if (Environment.GetEnvironmentVariable("XSG_KEYBOARD") != "1")
            return;
        var show = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        show.Tick += (_, _) =>
        {
            show.Stop();
            Console.WriteLine("[Xsg] keyboard show");
            NativeKeyboard.Show();
            var hide = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            hide.Tick += (_, _) => { hide.Stop(); Console.WriteLine("[Xsg] keyboard hide"); NativeKeyboard.Hide(); };
            hide.Start();
        };
        show.Start();
    }

    private static class NativeKeyboard
    {
#if IOS
        private static UIKit.UITextField? s_field;

        public static void Show()
        {
            var window = UIKit.UIApplication.SharedApplication.ConnectedScenes.ToArray()
                .OfType<UIKit.UIWindowScene>().SelectMany(s => s.Windows).FirstOrDefault(w => w.IsKeyWindow);
            if (window == null) return;
            s_field ??= new UIKit.UITextField(new CoreGraphics.CGRect(0, -100, 10, 10));
            if (s_field.Superview == null) window.AddSubview(s_field);
            s_field.BecomeFirstResponder();
        }

        public static void Hide() => s_field?.ResignFirstResponder();
#else
        private static Android.Widget.EditText? s_field;

        public static void Show()
        {
            if (Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is not { } activity) return;
            if (s_field == null)
            {
                s_field = new Android.Widget.EditText(activity) { Alpha = 0 };
                activity.AddContentView(s_field, new Android.Views.ViewGroup.LayoutParams(1, 1));
            }
            s_field.RequestFocus();
            var ime = (Android.Views.InputMethods.InputMethodManager)activity.GetSystemService(Android.Content.Context.InputMethodService)!;
            ime.ShowSoftInput(s_field, Android.Views.InputMethods.ShowFlags.Forced);
        }

        public static void Hide()
        {
            if (s_field == null || Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is not { } activity) return;
            var ime = (Android.Views.InputMethods.InputMethodManager)activity.GetSystemService(Android.Content.Context.InputMethodService)!;
            ime.HideSoftInputFromWindow(s_field.WindowToken, Android.Views.InputMethods.HideSoftInputFlags.None);
            s_field.ClearFocus();
        }
#endif
    }
}
#endif
