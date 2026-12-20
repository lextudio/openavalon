// VoiceOver, Switch Control, Voice Control and UI tests on iOS: the elements of LibreWpfAccessibility as UIAccessibilityElements
// of the Metal view. UIKit asks the view for them only when such a client runs.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using ProGPU.Wpf.Interop;
using UIKit;

namespace LibreWPF.Hosting;

/// <summary>One WPF element for UIKit. It stays the same object as long as the element exists: the client's cursor is on it.</summary>
internal sealed class LibreWpfAccessibilityElement : UIAccessibilityElement
{
    // What UIKit's own controls are to a screen reader: UIAccessibilityTrait has no names for a text field and a switch, and
    // with these VoiceOver says what they are, and "on" and "off", in the user's language.
    private static ulong s_textField, s_switch;

    private readonly WeakReference<LibreWpfMetalView> _view;

    internal LibreWpfAccessibilityElement(LibreWpfMetalView view, AccessibleElement element) : base(view)
    {
        _view = new WeakReference<LibreWpfMetalView>(view);
        Element = element;
    }

    internal AccessibleElement Element { get; private set; }

    internal void Update(AccessibleElement element, double scale)
    {
        Element = element;
        AccessibilityLabel = element.Label;
        AccessibilityHint = element.Node.HelpText;
        AccessibilityTraits = GetTraits(element);
        AccessibilityValue = GetValue(element);
        AccessibilityFrameInContainerSpace = new CGRect(element.Bounds.X / scale, element.Bounds.Y / scale,
            element.Bounds.Width / scale, element.Bounds.Height / scale);
    }

    private static ulong GetTraits(AccessibleElement element)
    {
        // They are 0 until the system has loaded its accessibility code, which it does for such a client.
        if (s_textField == 0 || s_switch == 0)
        {
            using var toggle = new UISwitch();
            using var field = new UITextField();
            s_switch = (ulong)toggle.AccessibilityTraits;
            s_textField = (ulong)field.AccessibilityTraits;
        }
        UIAccessibilityTrait traits = element.Role switch
        {
            PortableAccessibilityRole.StaticText => UIAccessibilityTrait.StaticText,
            PortableAccessibilityRole.Image => UIAccessibilityTrait.Image,
            PortableAccessibilityRole.Header => UIAccessibilityTrait.Header,
            PortableAccessibilityRole.Link => UIAccessibilityTrait.Link,
            PortableAccessibilityRole.TextField => (UIAccessibilityTrait)s_textField,
            PortableAccessibilityRole.CheckBox => (UIAccessibilityTrait)s_switch,
            PortableAccessibilityRole.Button when element.IsCheckable => (UIAccessibilityTrait)s_switch,
            PortableAccessibilityRole.Button or PortableAccessibilityRole.RadioButton or PortableAccessibilityRole.ComboBox or
                PortableAccessibilityRole.PopUpButton or PortableAccessibilityRole.MenuItem or PortableAccessibilityRole.TabItem or
                PortableAccessibilityRole.DisclosureTriangle => UIAccessibilityTrait.Button,
            _ => UIAccessibilityTrait.None,
        };
        if (element.IsAdjustable) traits |= UIAccessibilityTrait.Adjustable;
        if (element.Node.IsSelected) traits |= UIAccessibilityTrait.Selected;
        if (!element.Node.Enabled) traits |= UIAccessibilityTrait.NotEnabled;
        return (ulong)traits;
    }

    private static string? GetValue(AccessibleElement element)
    {
        if (element.IsCheckable) return element.IsChecked ? "1" : "0";
        if (!element.HasRange) return element.Role == PortableAccessibilityRole.RadioButton ? null : element.Value;
        // As UISlider and UIProgressView: how far it is.
        double part = (element.RangeValue - element.Node.Minimum!.Value) / (element.Node.Maximum!.Value - element.Node.Minimum.Value);
        return part.ToString("P0", CultureInfo.CurrentCulture);
    }

    // The client's actions. They reach UIKit's informal protocol by their selectors.
    private bool Run(Func<AccessibleElement, bool> action) => _view.TryGetTarget(out LibreWpfMetalView? view) && view.RunAccessibility(Element, action);

    // False where WPF has no action for the element: UIKit then taps it.
    [Export("accessibilityActivate")]
    public bool Activate() => Element.Node.Enabled && Run(static element => element.Press());

    [Export("accessibilityIncrement")]
    public void Increment() => Run(static element => element.Step(+1));

    [Export("accessibilityDecrement")]
    public void Decrement() => Run(static element => element.Step(-1));

    // UIKit names a vertical direction by where the scroll bar goes, and a horizontal one by where the fingers go.
    [Export("accessibilityScroll:")]
    public bool Scroll(UIAccessibilityScrollDirection direction) => Run(element => direction switch
    {
        UIAccessibilityScrollDirection.Up => element.Scroll(PortableAccessibilityScroll.Up),
        UIAccessibilityScrollDirection.Down => element.Scroll(PortableAccessibilityScroll.Down),
        UIAccessibilityScrollDirection.Left => element.Scroll(PortableAccessibilityScroll.Right),
        UIAccessibilityScrollDirection.Right => element.Scroll(PortableAccessibilityScroll.Left),
        UIAccessibilityScrollDirection.Next => element.Scroll(PortableAccessibilityScroll.Down) || element.Scroll(PortableAccessibilityScroll.Right),
        UIAccessibilityScrollDirection.Previous => element.Scroll(PortableAccessibilityScroll.Up) || element.Scroll(PortableAccessibilityScroll.Left),
        _ => false,
    });

    [Export("accessibilityElementDidBecomeFocused")]
    public void DidBecomeFocused() => Run(static element =>
    {
        element.BringIntoView();
        return true;
    });
}

internal sealed partial class LibreWpfMetalView
{
    private LibreWpfAccessibility? _accessibility;
    private Dictionary<string, LibreWpfAccessibilityElement> _accessible = new(StringComparer.Ordinal);
    private NSObject[] _accessibleList = [];

    internal void StartAccessibility(LibreWpfSurfaceHost host)
    {
        _accessibility = new LibreWpfAccessibility(host);
        _accessibility.Changed += OnAccessibilityChanged;
        _accessibility.Notified += OnAccessibilityNotified;
    }

    internal void StopAccessibility()
    {
        _accessibility?.Dispose();
        _accessibility = null;
        _accessible.Clear();
        _accessibleList = [];
    }

    internal void UpdateAccessibility() => _accessibility?.Update();

    [Export("isAccessibilityElement")]
    public bool IsAccessible => false;

    [Export("accessibilityElements")]
    public NSArray? AccessibleElements
    {
        get
        {
            if (_accessibility == null) return null;
            bool started = _accessibility.IsStarted;
            IReadOnlyList<AccessibleElement> elements = _accessibility.Elements;
            if (!started) UpdateAccessibleElements(elements);
            // A web page in the view is accessible by itself.
            return NSArray.FromNSObjects([.. _accessibleList, .. Subviews]);
        }
    }

    internal bool RunAccessibility(AccessibleElement element, Func<AccessibleElement, bool> action)
    {
        if (_accessibility == null) return false;
        bool done = action(element);
        // The client reads the new value right after the action.
        LibreWpfSurfaceHost.PumpDispatcher();
        _accessibility.Refresh();
        return done;
    }

    private void UpdateAccessibleElements(IReadOnlyList<AccessibleElement> elements)
    {
        double scale = ContentScaleFactor;
        var known = new Dictionary<string, LibreWpfAccessibilityElement>(StringComparer.Ordinal);
        var list = new List<NSObject>();
        foreach (AccessibleElement element in elements)
        {
            if (!element.IsStop) continue;
            if (!_accessible.TryGetValue(element.Id, out LibreWpfAccessibilityElement? shown))
                shown = new LibreWpfAccessibilityElement(this, element);
            shown.Update(element, scale);
            known[element.Id] = shown;
            list.Add(shown);
        }
        _accessible = known;
        _accessibleList = [.. list];
    }

    private void OnAccessibilityChanged(bool newTop)
    {
        string[] before = [.. _accessible.Keys];
        UpdateAccessibleElements(_accessibility!.Elements);
        if (newTop)
        {
            // A window or a menu opened or closed: the client starts at its first element.
            AccessibleElement? first = _accessibility.FirstOnTop;
            UIAccessibility.PostNotification(UIAccessibilityPostNotification.ScreenChanged, first != null ? _accessible.GetValueOrDefault(first.Id) : null);
        }
        else if (!before.SequenceEqual(_accessible.Keys))
        {
            UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, null);
        }
    }

    private void OnAccessibilityNotified(string id, PortableAccessibilityNotification notification)
    {
        // Focus and a changed live region are known before the elements are read again.
        if (notification == PortableAccessibilityNotification.LiveRegionChanged)
        {
            CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                _accessibility?.Refresh();
                if (_accessibility?.Find(id) is { } element && (element.Value ?? element.Label) is { } text)
                    UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, new NSString(text));
            });
        }
        else if (notification == PortableAccessibilityNotification.FocusedElementChanged && _accessible.TryGetValue(id, out var focused))
        {
            UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, focused);
        }
    }
}
