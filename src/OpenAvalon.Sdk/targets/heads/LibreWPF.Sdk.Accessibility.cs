// What a screen reader (VoiceOver, TalkBack) finds on a LibreWPF surface, from WPF's own automation peers: the window on top
// and its popups, as PresentationFramework's accessibility source publishes them (the macOS host uses the same source). The
// platform files (LibreWPF.Sdk.Accessibility.iOS.cs, .Android.cs) show these elements to the system and pass its actions on.
// Nothing is built before a client asks for the first time.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ProGPU.Wpf.Interop;

namespace LibreWPF.Hosting;

/// <summary>One element a screen reader stops at, or (<see cref="IsStop"/> false) one whose content it can scroll.</summary>
internal sealed class AccessibleElement
{
    public required string Id { get; init; }
    public required IPortableAccessibilitySource Source { get; init; }
    public required PortableAccessibilityNode Node { get; init; }
    public bool IsStop { get; init; }
    public string? Label { get; init; }
    public string? Value { get; init; }
    /// <summary>In the surface's pixels: the part that can be seen, or a strip at the edge behind which the element is.</summary>
    public Rect Bounds { get; init; }
    /// <summary>Scrolled out of sight, at least in part.</summary>
    public bool IsClipped { get; init; }
    /// <summary>The nearest element around this one that scrolls.</summary>
    public AccessibleElement? Scroller { get; init; }

    public PortableAccessibilityRole Role => Node.Role;
    public bool IsCheckable => Role == PortableAccessibilityRole.CheckBox ||
        (Role == PortableAccessibilityRole.Button && Node.Value is "on" or "off");
    public bool IsChecked => Role == PortableAccessibilityRole.RadioButton ? Node.IsSelected : Node.Value == "on";
    public bool HasRange => Node is { Minimum: { } minimum, Maximum: { } maximum } && maximum > minimum;
    public bool IsAdjustable => HasRange && Node.Enabled && Role is PortableAccessibilityRole.Slider or PortableAccessibilityRole.Incrementor;
    public double RangeValue =>
        double.TryParse(Node.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : Node.Minimum ?? 0;

    public bool Press() => Role == PortableAccessibilityRole.TextField ? Source.TryRequestFocus(Id) : Source.PerformPress(Id);

    /// <summary>A step of a tenth of the range, as the platforms' own sliders make for a screen reader.</summary>
    public bool Step(int direction) => IsAdjustable &&
        Source.TrySetRangeValue(Id, RangeValue + direction * (Node.Maximum!.Value - Node.Minimum!.Value) / 10);

    /// <summary>Scrolls the nearest scroller, this element included, that can go that way.</summary>
    public bool Scroll(PortableAccessibilityScroll direction)
    {
        for (AccessibleElement? element = this; element != null; element = element.Scroller)
        {
            if ((element.Node.Scroll & direction) != 0 && element.Source.TryScroll(element.Id, direction))
                return true;
        }
        return false;
    }

    public void BringIntoView()
    {
        if (IsClipped)
            Source.TryBringIntoView(Id);
    }
}

internal sealed class LibreWpfAccessibility(LibreWpfSurfaceHost host) : IDisposable
{
    private sealed class Root(IPortableAccessibilitySource source, HostedPopup? popup)
    {
        public IPortableAccessibilitySource Source { get; } = source;
        public HostedPopup? Popup { get; } = popup;
        public long Revision { get; set; } = -1;
        public Rect Place { get; set; }
    }

    private readonly Dictionary<object, Root> _roots = new(ReferenceEqualityComparer.Instance);
    private List<AccessibleElement> _elements = [];
    private object? _top;
    private long _built, _builtFrame;
    private bool _started, _changed, _updating;

    /// <summary>A client has asked for the elements.</summary>
    public bool IsStarted => _started;

    public IReadOnlyList<AccessibleElement> Elements
    {
        get
        {
            if (!_started)
            {
                _started = true;
                UpdateRoots();
                Build();
            }
            return _elements;
        }
    }

    /// <summary>The elements changed: true when another window or a menu is on top now.</summary>
    public event Action<bool>? Changed;

    /// <summary>The element with this id got the keyboard focus, or its live region changed.</summary>
    public event Action<string, PortableAccessibilityNotification>? Notified;

    /// <summary>The first stop in the window or menu on top.</summary>
    public AccessibleElement? FirstOnTop => _top != null && _roots.TryGetValue(_top, out Root? root)
        ? _elements.Find(element => element.IsStop && ReferenceEquals(element.Source, root.Source))
        : null;

    public AccessibleElement? Find(string id) => _elements.Find(element => element.Id == id);

    /// <summary>The element under a point, in pixels: the smallest one.</summary>
    public AccessibleElement? HitTest(double x, double y)
    {
        AccessibleElement? found = null;
        foreach (AccessibleElement element in Elements)
        {
            if (!element.IsStop || !element.Bounds.Contains(x, y))
                continue;
            // A popup comes after the window it covers.
            if (found == null || !ReferenceEquals(found.Source, element.Source) ||
                element.Bounds.Width * element.Bounds.Height <= found.Bounds.Width * found.Bounds.Height)
                found = element;
        }
        return found;
    }

    /// <summary>Looks for changes; the platform calls it every frame, and it does nothing before a client has asked.</summary>
    public void Update() => Update(force: false);

    /// <summary>Reads the elements now: a client looks at them right after its action.</summary>
    public void Refresh() => Update(force: true);

    private void Update(bool force)
    {
        if (!_started || _updating)
            return;
        _updating = true;
        bool rebuilt = false, newTop = false;
        try
        {
            newTop = UpdateRoots();
            _changed |= newTop || _roots.Values.Any(root => root.Revision != root.Source.Revision || root.Place != PlaceOf(root));
            // A tree that keeps changing is read a few times a second. An animation that moves elements by a transform is not
            // reported by the source: the frames it draws tell.
            long now = Environment.TickCount64;
            if (force || newTop || (_changed && now - _built >= 200) || (_builtFrame != host.RenderedFrames && now - _built >= 500))
            {
                List<AccessibleElement> before = _elements;
                _builtFrame = host.RenderedFrames;
                Build();
                _built = now;
                _changed = false;
                rebuilt = newTop || !before.SequenceEqual(_elements, s_sameContent);
            }
        }
        finally
        {
            _updating = false;
        }
        if (rebuilt)
            Changed?.Invoke(newTop);
    }

    private static readonly IEqualityComparer<AccessibleElement> s_sameContent = EqualityComparer<AccessibleElement>.Create(
        static (x, y) => x!.Node == y!.Node && x.Bounds == y.Bounds && x.IsStop == y.IsStop && x.Label == y.Label && x.Value == y.Value,
        static element => element.Id.GetHashCode());

    private static Rect PlaceOf(Root root) =>
        root.Popup is { } popup ? new Rect(popup.X, popup.Y, popup.Width * popup.Scale, popup.Height * popup.Scale) : default;

    // The window on top and its visible popups. The content of a drop-down is read with its ComboBox.
    private bool UpdateRoots()
    {
        var wanted = new List<(object Root, HostedPopup? Popup)>();
        if (((object?)host.ActiveWindow ?? host.Root) is FrameworkElement window)
            wanted.Add((window, null));
        object? top = wanted.Count > 0 ? wanted[0].Root : null;
        foreach (HostedPopup popup in host.Popups)
        {
            if (!host.IsShown(popup) || popup.Source.RootVisual is not FrameworkElement root ||
                LibreWpfPopupService.FindPopup(root) is { TemplatedParent: ComboBox })
                continue;
            wanted.Add((root, popup));
            // A menu closes when anything else is touched: it is what the user is in. A tool tip is not.
            if (LibreWpfPopupService.FindPopup(root) is { StaysOpen: false })
                top = root;
        }
        foreach (object gone in _roots.Keys.Where(key => !wanted.Exists(root => ReferenceEquals(root.Root, key))).ToArray())
        {
            Release(_roots[gone]);
            _roots.Remove(gone);
            _changed = true;
        }
        foreach (var (root, popup) in wanted)
        {
            if (_roots.ContainsKey(root) ||
                PortableWpfServiceRegistry.PopupAccessibilitySourceFactory?.Invoke(root) is not { } source)
                continue;
            source.SetNotificationSink((id, notification) => Notified?.Invoke(id, notification));
            _roots.Add(root, new Root(source, popup));
            _changed = true;
        }
        _order = wanted.ConvertAll(root => root.Root);
        bool newTop = !ReferenceEquals(top, _top);
        _top = top;
        return newTop;
    }

    private List<object> _order = [];

    private void Build()
    {
        var elements = new List<AccessibleElement>();
        foreach (object key in _order)
        {
            if (!_roots.TryGetValue(key, out Root? root))
                continue;
            // Read before the nodes: a change meanwhile is seen at the next update.
            root.Revision = root.Source.Revision;
            root.Place = PlaceOf(root);
            Rect surface = new(0, 0, host.PixelWidth, host.PixelHeight);
            double scale = root.Popup?.Scale ?? host.PopupDeviceScale;
            AddElements(elements, root.Source, root.Source.CreateNodes(), surface,
                frame => new Rect(root.Place.X + frame.X * scale, root.Place.Y + frame.Y * scale, frame.Width * scale, frame.Height * scale));
        }
        _elements = elements;
    }

    // The source's tree has every element with a peer. A screen reader on a phone moves through one list, so a container is no
    // stop of its own, and the text inside a button or a list item is its label rather than another stop.
    internal static void AddElements(List<AccessibleElement> elements, IPortableAccessibilitySource source,
        IReadOnlyList<PortableAccessibilityNode> nodes, Rect surface, Func<PortableAccessibilityFrame, Rect> place)
    {
        var byId = new Dictionary<string, PortableAccessibilityNode>(StringComparer.Ordinal);
        foreach (PortableAccessibilityNode node in nodes)
            byId[node.Id] = node;
        // The text that each element takes over from the text elements in it.
        var texts = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var parents = new HashSet<string>(StringComparer.Ordinal);
        foreach (PortableAccessibilityNode node in nodes)
        {
            if (node.ParentId != null)
                parents.Add(node.ParentId);
            if (node.Role is not (PortableAccessibilityRole.StaticText or PortableAccessibilityRole.Image or PortableAccessibilityRole.Header))
                continue;
            if (TextOwner(node, byId) is not { } owner)
                continue;
            // An Expander holds its content too: only its header is its label.
            if (owner.Role == PortableAccessibilityRole.DisclosureTriangle && node.Label != owner.Label)
                continue;
            taken.Add(node.Id);
            if (node.Label == null)
                continue;
            if (!texts.TryGetValue(owner.Id, out List<string>? list))
                texts[owner.Id] = list = [];
            list.Add(node.Label);
        }

        var scrollers = new Dictionary<string, AccessibleElement>(StringComparer.Ordinal);
        foreach (PortableAccessibilityNode node in nodes)
        {
            AccessibleElement? scroller = null;
            for (string? id = node.ParentId; id != null && scroller == null; id = byId.TryGetValue(id, out var parent) ? parent.ParentId : null)
                scrollers.TryGetValue(id, out scroller);
            string? text = texts.TryGetValue(node.Id, out List<string>? parts) ? string.Join(", ", parts) : null;
            string? label = node.Label, value = node.IsSecure ? null : node.Value;
            if (node.Role == PortableAccessibilityRole.ComboBox)
                value ??= text;
            else
                label ??= text;
            bool stop = !taken.Contains(node.Id) && IsStop(node, label, parents.Contains(node.Id));
            if (!stop && node.Scroll == PortableAccessibilityScroll.None)
                continue;
            Rect bounds = Clip(place(node.Frame), scroller?.Bounds ?? surface, out bool clipped);
            var element = new AccessibleElement
            {
                Id = node.Id, Source = source, Node = node, IsStop = stop, Label = label, Value = value,
                Bounds = bounds, IsClipped = clipped, Scroller = scroller,
            };
            elements.Add(element);
            if (node.Scroll != PortableAccessibilityScroll.None)
                scrollers[node.Id] = element;
        }
    }

    // The element whose label this text is: the nearest one that takes text, if no other stop is in between.
    private static PortableAccessibilityNode? TextOwner(PortableAccessibilityNode node, Dictionary<string, PortableAccessibilityNode> byId)
    {
        for (string? id = node.ParentId; id != null && byId.TryGetValue(id, out PortableAccessibilityNode parent); id = parent.ParentId)
        {
            switch (parent.Role)
            {
                case PortableAccessibilityRole.Button or PortableAccessibilityRole.Link or PortableAccessibilityRole.MenuItem or
                    PortableAccessibilityRole.ListItem or PortableAccessibilityRole.TreeItem or PortableAccessibilityRole.TabItem or
                    PortableAccessibilityRole.Cell or PortableAccessibilityRole.ComboBox or PortableAccessibilityRole.PopUpButton or
                    PortableAccessibilityRole.CheckBox or PortableAccessibilityRole.RadioButton or
                    PortableAccessibilityRole.DisclosureTriangle:
                    return parent;
                // A cell of a DataGrid has no role of its own.
                case PortableAccessibilityRole.Group when parent.IsFocusable && parent.ParentId != null && parent.Label != null:
                    return parent;
            }
        }
        return null;
    }

    private static bool IsStop(PortableAccessibilityNode node, string? label, bool hasChildren) => node.Role switch
    {
        PortableAccessibilityRole.StaticText or PortableAccessibilityRole.Image or PortableAccessibilityRole.Header => label != null,
        PortableAccessibilityRole.ListItem or PortableAccessibilityRole.Cell => label != null,
        PortableAccessibilityRole.Button or PortableAccessibilityRole.Link or PortableAccessibilityRole.TextField or
            PortableAccessibilityRole.CheckBox or PortableAccessibilityRole.RadioButton or PortableAccessibilityRole.ComboBox or
            PortableAccessibilityRole.PopUpButton or PortableAccessibilityRole.Slider or PortableAccessibilityRole.Incrementor or
            PortableAccessibilityRole.MenuItem or PortableAccessibilityRole.TreeItem or PortableAccessibilityRole.TabItem or
            PortableAccessibilityRole.ProgressBar or PortableAccessibilityRole.DisclosureTriangle => true,
        // The root is the window. Something drawn by the application, or a cell of a DataGrid, with a name.
        PortableAccessibilityRole.Group => label != null && node.ParentId != null && (!hasChildren || node.IsFocusable),
        _ => false,
    };

    // The part of an element inside its scroller; for one that is scrolled out of sight a strip at the nearest edge, so that the
    // screen reader can still go there (it is then scrolled into view).
    private static Rect Clip(Rect bounds, Rect view, out bool clipped)
    {
        double left = Math.Clamp(bounds.Left, view.Left, Math.Max(view.Left, view.Right - 1));
        double top = Math.Clamp(bounds.Top, view.Top, Math.Max(view.Top, view.Bottom - 1));
        double right = Math.Clamp(bounds.Right, left + 1, Math.Max(left + 1, view.Right));
        double bottom = Math.Clamp(bounds.Bottom, top + 1, Math.Max(top + 1, view.Bottom));
        var part = new Rect(left, top, right - left, bottom - top);
        clipped = bounds.Left < part.Left - 1 || bounds.Top < part.Top - 1 || bounds.Right > part.Right + 1 || bounds.Bottom > part.Bottom + 1;
        return part;
    }

    private static void Release(Root root)
    {
        root.Source.SetNotificationSink(null);
        (root.Source as IDisposable)?.Dispose();
    }

    public void Dispose()
    {
        foreach (Root root in _roots.Values)
            Release(root);
        _roots.Clear();
        _elements = [];
        _started = false;
    }
}
