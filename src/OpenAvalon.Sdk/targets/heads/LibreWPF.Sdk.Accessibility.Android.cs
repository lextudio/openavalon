// TalkBack, Switch Access and UI tests on Android: the elements of LibreWpfAccessibility as the virtual children of the
// SurfaceView. Android asks the view's AccessibilityNodeProvider for them only when such a client runs. An element that scrolls
// is the parent of what it scrolls, because TalkBack scrolls the parent when it reaches the last child.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Android.OS;
using Android.Views;
using Android.Views.Accessibility;
using ProGPU.Wpf.Interop;
using NodeAction = Android.Views.Accessibility.AccessibilityNodeInfo.AccessibilityAction;

namespace LibreWPF.Hosting;

internal sealed partial class LibreWpfSurfaceView
{
    private LibreWpfAccessibilityProvider? _accessibility;

    // Every frame. The host outlives an activity that Android recreates, and then gets a new view.
    internal void UpdateAccessibility(LibreWpfSurfaceHost host)
    {
        if (_accessibility == null)
        {
            ImportantForAccessibility = ImportantForAccessibility.Yes;
            _accessibility = new LibreWpfAccessibilityProvider(this, _owner, host);
        }
        _accessibility.Update();
    }

    internal void StopAccessibility()
    {
        _accessibility?.Stop();
        _accessibility = null;
    }

    public override AccessibilityNodeProvider? AccessibilityNodeProvider => _accessibility ?? base.AccessibilityNodeProvider;

    // With TalkBack a finger on the screen hovers.
    protected override bool DispatchHoverEvent(MotionEvent? e) =>
        (e != null && _accessibility?.Hover(e) == true) || base.DispatchHoverEvent(e);
}

internal sealed class LibreWpfAccessibilityProvider : AccessibilityNodeProvider
{
    private const int None = int.MinValue;

    private readonly LibreWpfSurfaceView _view;
    private readonly LibreWpfSurfaceActivity _activity;
    private readonly LibreWpfAccessibility _elements;
    private readonly AccessibilityManager _manager;
    // Android names virtual views by number; an element keeps its number.
    private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> _ids = [];
    private int _cursor = None, _hovered = None;

    internal LibreWpfAccessibilityProvider(LibreWpfSurfaceView view, LibreWpfSurfaceActivity activity, LibreWpfSurfaceHost host)
    {
        _view = view;
        _activity = activity;
        _manager = (AccessibilityManager)activity.GetSystemService(Android.Content.Context.AccessibilityService)!;
        _elements = new LibreWpfAccessibility(host);
        _elements.Changed += OnChanged;
        _elements.Notified += OnNotified;
    }

    internal void Stop() => _elements.Dispose();

    internal void Update() => _elements.Update();

    private int NumberOf(AccessibleElement element)
    {
        if (!_numbers.TryGetValue(element.Id, out int number))
        {
            number = _numbers.Count + 1;
            _numbers.Add(element.Id, number);
            _ids.Add(number, element.Id);
        }
        return number;
    }

    private AccessibleElement? Find(int number) => _ids.TryGetValue(number, out string? id) ? _elements.Find(id) : null;

    public override AccessibilityNodeInfo? CreateAccessibilityNodeInfo(int virtualViewId)
    {
        IReadOnlyList<AccessibleElement> elements = _elements.Elements;
        if (virtualViewId == HostViewId)
        {
            AccessibilityNodeInfo view = NewInfo(None);
            _view.OnInitializeAccessibilityNodeInfo(view);
            foreach (AccessibleElement child in elements)
            {
                if (child.Scroller == null) view.AddChild(_view, NumberOf(child));
            }
            return view;
        }
        if (Find(virtualViewId) is not { } element) return null;
        AccessibilityNodeInfo info = NewInfo(virtualViewId);
        info.PackageName = _activity.PackageName;
        info.ClassName = GetClassName(element);
        if (element.Scroller != null) info.SetParent(_view, NumberOf(element.Scroller));
        else info.SetParent(_view);
        foreach (AccessibleElement child in elements)
        {
            if (ReferenceEquals(child.Scroller, element)) info.AddChild(_view, NumberOf(child));
        }

        int[] origin = new int[2];
        _view.GetLocationOnScreen(origin);
        System.Windows.Rect bounds = element.Bounds;
        info.SetBoundsInScreen(new Android.Graphics.Rect(origin[0] + (int)bounds.Left, origin[1] + (int)bounds.Top,
            origin[0] + (int)Math.Ceiling(bounds.Right), origin[1] + (int)Math.Ceiling(bounds.Bottom)));
        info.VisibleToUser = _view.IsShown;
        info.Enabled = element.Node.Enabled;
        AddScrolling(info, element);
        if (!element.IsStop) return info;

        AddText(info, element);
        info.ImportantForAccessibility = true;
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            info.ScreenReaderFocusable = true;
            info.Heading = element.Role == PortableAccessibilityRole.Header;
        }
        info.Selected = element.Node.IsSelected && element.Role != PortableAccessibilityRole.RadioButton;
        info.Password = element.Node.IsSecure;
        info.LiveRegion = element.Node.LiveSetting switch
        {
            1 => AccessibilityLiveRegion.Polite,
            2 => AccessibilityLiveRegion.Assertive,
            _ => AccessibilityLiveRegion.None,
        };
        AddAction(info, _cursor == virtualViewId ? NodeAction.ActionClearAccessibilityFocus : NodeAction.ActionAccessibilityFocus);
        info.AccessibilityFocused = _cursor == virtualViewId;
        if (!element.Node.Enabled) return info;

        info.Focusable = element.Node.IsFocusable;
        info.Focused = element.Node.IsFocused;
        if (element.Node.IsFocusable && !element.Node.IsFocused) AddAction(info, NodeAction.ActionFocus);
        if (IsClickable(element))
        {
            info.Clickable = true;
            AddAction(info, NodeAction.ActionClick);
        }
        if (element.Node.IsExpanded is { } expanded)
            AddAction(info, expanded ? NodeAction.ActionCollapse : NodeAction.ActionExpand);
        if (element.Role == PortableAccessibilityRole.TextField)
        {
            info.Editable = true;
            AddAction(info, NodeAction.ActionSetText);
            if (element.Node.SelectionStart >= 0)
                info.SetTextSelection(element.Node.SelectionStart, element.Node.SelectionStart + element.Node.SelectionLength);
        }
        if (element.IsAdjustable)
        {
            AddAction(info, NodeAction.ActionSetProgress);
            if (element.RangeValue < element.Node.Maximum) AddAction(info, NodeAction.ActionScrollForward);
            if (element.RangeValue > element.Node.Minimum) AddAction(info, NodeAction.ActionScrollBackward);
        }
        return info;
    }

    private AccessibilityNodeInfo NewInfo(int number)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
            return number == None ? new AccessibilityNodeInfo(_view) : new AccessibilityNodeInfo(_view, number);
#pragma warning disable CA1422 // Obsolete since Android 13.
        return (number == None ? AccessibilityNodeInfo.Obtain(_view) : AccessibilityNodeInfo.Obtain(_view, number))!;
#pragma warning restore CA1422
    }

    private static void AddAction(AccessibilityNodeInfo info, NodeAction? action)
    {
        if (action != null) info.AddAction(action);
    }

    private static void AddText(AccessibilityNodeInfo info, AccessibleElement element)
    {
        if (element.Role == PortableAccessibilityRole.TextField)
        {
            info.Text = element.Value;
            info.HintText = element.Label;
            info.ShowingHintText = false;
        }
        else if (element.IsCheckable || element.Role == PortableAccessibilityRole.RadioButton)
        {
            info.Text = element.Label;
            info.Checkable = true;
#pragma warning disable CA1422 // Android 16 has a third state; the two are what WPF reports here.
            info.Checked = element.IsChecked;
#pragma warning restore CA1422
        }
        else if (element.HasRange)
        {
            info.ContentDescription = element.Label;
            float minimum = (float)element.Node.Minimum!.Value, maximum = (float)element.Node.Maximum!.Value;
            // TalkBack reads a range as a percentage.
#pragma warning disable CA1422
            info.SetRangeInfo(AccessibilityNodeInfo.RangeInfo.Obtain(Android.Views.Accessibility.RangeType.Float, minimum, maximum, (float)element.RangeValue));
#pragma warning restore CA1422
        }
        else if (element.Value is { Length: > 0 } value && value != element.Label)
        {
            info.Text = value;
            if (element.Label != null) info.ContentDescription = element.Label + ", " + value;
        }
        else
        {
            info.Text = element.Label;
        }
        if (element.Node.HelpText is { } help && OperatingSystem.IsAndroidVersionAtLeast(28)) info.TooltipText = help;
    }

    private static void AddScrolling(AccessibilityNodeInfo info, AccessibleElement element)
    {
        PortableAccessibilityScroll scroll = element.Node.Scroll;
        if (scroll == PortableAccessibilityScroll.None) return;
        info.Scrollable = true;
        if ((scroll & (PortableAccessibilityScroll.Down | PortableAccessibilityScroll.Right)) != 0) AddAction(info, NodeAction.ActionScrollForward);
        if ((scroll & (PortableAccessibilityScroll.Up | PortableAccessibilityScroll.Left)) != 0) AddAction(info, NodeAction.ActionScrollBackward);
        if ((scroll & PortableAccessibilityScroll.Down) != 0) AddAction(info, NodeAction.ActionScrollDown);
        if ((scroll & PortableAccessibilityScroll.Up) != 0) AddAction(info, NodeAction.ActionScrollUp);
        if ((scroll & PortableAccessibilityScroll.Left) != 0) AddAction(info, NodeAction.ActionScrollLeft);
        if ((scroll & PortableAccessibilityScroll.Right) != 0) AddAction(info, NodeAction.ActionScrollRight);
    }

    private static bool IsClickable(AccessibleElement element) => element.Role is PortableAccessibilityRole.Button or
        PortableAccessibilityRole.Link or PortableAccessibilityRole.CheckBox or PortableAccessibilityRole.RadioButton or
        PortableAccessibilityRole.ComboBox or PortableAccessibilityRole.PopUpButton or PortableAccessibilityRole.MenuItem or
        PortableAccessibilityRole.ListItem or PortableAccessibilityRole.TreeItem or PortableAccessibilityRole.TabItem or
        PortableAccessibilityRole.Cell or PortableAccessibilityRole.TextField or PortableAccessibilityRole.DisclosureTriangle;

    // TalkBack says what an element is by the class of the Android control it resembles.
    private static string GetClassName(AccessibleElement element) => element.Role switch
    {
        PortableAccessibilityRole.CheckBox => "android.widget.CheckBox",
        PortableAccessibilityRole.Button when element.IsCheckable => "android.widget.ToggleButton",
        PortableAccessibilityRole.Button or PortableAccessibilityRole.PopUpButton or PortableAccessibilityRole.DisclosureTriangle => "android.widget.Button",
        PortableAccessibilityRole.RadioButton => "android.widget.RadioButton",
        PortableAccessibilityRole.TextField => "android.widget.EditText",
        PortableAccessibilityRole.ComboBox => "android.widget.Spinner",
        PortableAccessibilityRole.Slider or PortableAccessibilityRole.Incrementor => "android.widget.SeekBar",
        PortableAccessibilityRole.ProgressBar => "android.widget.ProgressBar",
        PortableAccessibilityRole.Image => "android.widget.ImageView",
        PortableAccessibilityRole.StaticText or PortableAccessibilityRole.Header or PortableAccessibilityRole.Link => "android.widget.TextView",
        PortableAccessibilityRole.List or PortableAccessibilityRole.Tree or PortableAccessibilityRole.Table => "android.widget.ListView",
        _ when element.Node.Scroll != PortableAccessibilityScroll.None => "android.widget.ScrollView",
        _ => "android.view.View",
    };

    public override bool PerformAction(int virtualViewId, Android.Views.Accessibility.Action action, Bundle? arguments)
    {
        if (virtualViewId == HostViewId) return _view.PerformAccessibilityAction(action, arguments);
        if (Find(virtualViewId) is not { } element) return false;
        bool done = Perform(virtualViewId, element, (int)action, arguments);
        // The client reads the new state right after the action.
        LibreWpfSurfaceHost.PumpDispatcher();
        _elements.Refresh();
        return done;
    }

    private bool Perform(int number, AccessibleElement element, int action, Bundle? arguments)
    {
        if (action == NodeAction.ActionAccessibilityFocus!.Id)
        {
            if (_cursor == number) return false;
            _cursor = number;
            element.BringIntoView();
            _view.Invalidate();
            Send(number, EventTypes.ViewAccessibilityFocused);
            return true;
        }
        if (action == NodeAction.ActionClearAccessibilityFocus!.Id)
        {
            if (_cursor != number) return false;
            _cursor = None;
            _view.Invalidate();
            Send(number, EventTypes.ViewAccessibilityFocusCleared);
            return true;
        }
        if (!element.Node.Enabled) return false;
        if (action == NodeAction.ActionClick!.Id)
        {
            if (!element.Press()) return false;
            Send(number, EventTypes.ViewClicked);
            return true;
        }
        if (action == NodeAction.ActionFocus!.Id) return element.Source.TryRequestFocus(element.Id);
        if (action == NodeAction.ActionExpand!.Id) return element.Source.TrySetExpanded(element.Id, true);
        if (action == NodeAction.ActionCollapse!.Id) return element.Source.TrySetExpanded(element.Id, false);
        if (action == NodeAction.ActionSetText!.Id)
            return element.Source.TrySetValue(element.Id,
                arguments?.GetCharSequence(AccessibilityNodeInfo.ActionArgumentSetTextCharsequence)?.ToString() ?? "");
        if (action == NodeAction.ActionSetProgress!.Id)
            return arguments != null && element.IsAdjustable &&
                element.Source.TrySetRangeValue(element.Id, arguments.GetFloat(AccessibilityNodeInfo.ActionArgumentProgressValue));
        if (element.IsAdjustable)
        {
            if (action == NodeAction.ActionScrollForward!.Id) return element.Step(+1);
            if (action == NodeAction.ActionScrollBackward!.Id) return element.Step(-1);
        }
        PortableAccessibilityScroll able = element.Node.Scroll;
        PortableAccessibilityScroll direction =
            action == NodeAction.ActionScrollForward!.Id ? FirstOf(able, PortableAccessibilityScroll.Down, PortableAccessibilityScroll.Right) :
            action == NodeAction.ActionScrollBackward!.Id ? FirstOf(able, PortableAccessibilityScroll.Up, PortableAccessibilityScroll.Left) :
            action == NodeAction.ActionScrollDown!.Id ? PortableAccessibilityScroll.Down :
            action == NodeAction.ActionScrollUp!.Id ? PortableAccessibilityScroll.Up :
            action == NodeAction.ActionScrollLeft!.Id ? PortableAccessibilityScroll.Left :
            action == NodeAction.ActionScrollRight!.Id ? PortableAccessibilityScroll.Right :
            PortableAccessibilityScroll.None;
        if (direction == PortableAccessibilityScroll.None || !element.Source.TryScroll(element.Id, direction)) return false;
        Send(number, EventTypes.ViewScrolled);
        return true;
    }

    private static PortableAccessibilityScroll FirstOf(PortableAccessibilityScroll able, PortableAccessibilityScroll first, PortableAccessibilityScroll second) =>
        (able & first) != 0 ? first : able & second;

    public override AccessibilityNodeInfo? FindFocus(Android.Views.Accessibility.NodeFocus focus)
    {
        if (focus == Android.Views.Accessibility.NodeFocus.Accessibility)
            return _cursor == None ? null : CreateAccessibilityNodeInfo(_cursor);
        AccessibleElement? focused = _elements.Elements.FirstOrDefault(element => element.IsStop && element.Node.IsFocused);
        return focused == null ? null : CreateAccessibilityNodeInfo(NumberOf(focused));
    }

    /// <summary>A finger that explores the screen: the client hears which element it is on.</summary>
    internal bool Hover(MotionEvent e)
    {
        if (!_manager.IsEnabled || !_manager.IsTouchExplorationEnabled) return false;
        int number = None;
        if (e.ActionMasked != MotionEventActions.HoverExit && _elements.HitTest(e.GetX(), e.GetY()) is { } element)
            number = NumberOf(element);
        if (number == _hovered) return number != None;
        int left = _hovered;
        _hovered = number;
        if (number != None) Send(number, EventTypes.ViewHoverEnter);
        if (left != None) Send(left, EventTypes.ViewHoverExit);
        return number != None || left != None;
    }

    private void OnChanged(bool newTop)
    {
        if (_cursor != None && Find(_cursor) == null) _cursor = None;
        if (newTop && _elements.FirstOnTop is { } first)
        {
            // A window or a menu opened or closed: the client starts at its first element.
            Send(NumberOf(first), EventTypes.ViewFocused);
        }
        Send(HostViewId, EventTypes.WindowContentChanged);
    }

    private void OnNotified(string id, PortableAccessibilityNotification notification)
    {
        if (notification == PortableAccessibilityNotification.FocusedElementChanged && _elements.Find(id) is { IsStop: true } element)
            Send(NumberOf(element), EventTypes.ViewFocused);
    }

    private void Send(int number, EventTypes type)
    {
        if (!_manager.IsEnabled || _view.Parent == null) return;
#pragma warning disable CA1422 // Obsolete since Android 13.
        AccessibilityEvent e = OperatingSystem.IsAndroidVersionAtLeast(30) ? new AccessibilityEvent((int)type) : AccessibilityEvent.Obtain(type)!;
#pragma warning restore CA1422
        e.PackageName = _activity.PackageName;
        if (number == HostViewId)
        {
            e.SetSource(_view);
            e.ContentChangeTypes = ContentChangeTypes.Subtree;
        }
        else
        {
            e.SetSource(_view, number);
            if (Find(number) is { } element)
            {
                e.ClassName = GetClassName(element);
                e.Enabled = element.Node.Enabled;
                if ((element.Label ?? element.Value) is { } text) e.Text!.Add(new Java.Lang.String(text));
            }
        }
        _view.Parent.RequestSendAccessibilityEvent(_view, e);
    }
}
