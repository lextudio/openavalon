namespace Microsoft.Web.WebView2.Core;

/// <summary>What the page may do and which of the engine's own features are on. A change applies at once.</summary>
public class CoreWebView2Settings
{
    private readonly Action _changed;
    private bool _isScriptEnabled = true;
    private bool _isWebMessageEnabled = true;
    private bool _areDefaultScriptDialogsEnabled = true;
    private bool _areDevToolsEnabled = true;
    private bool _areDefaultContextMenusEnabled = true;
    private bool _isZoomControlEnabled = true;
    private bool _areHostObjectsAllowed = true;
    private string _userAgent = string.Empty;

    internal CoreWebView2Settings(Action changed) => _changed = changed;

    /// <summary>Whether the page's scripts run. <see cref="CoreWebView2.ExecuteScriptAsync"/> runs either way.</summary>
    public bool IsScriptEnabled { get => _isScriptEnabled; set => Set(ref _isScriptEnabled, value); }

    /// <summary>Whether the page and the host can send each other messages.</summary>
    public bool IsWebMessageEnabled { get => _isWebMessageEnabled; set => Set(ref _isWebMessageEnabled, value); }

    /// <summary>Whether the engine shows <c>alert</c>, <c>confirm</c> and <c>prompt</c> itself.</summary>
    public bool AreDefaultScriptDialogsEnabled { get => _areDefaultScriptDialogsEnabled; set => Set(ref _areDefaultScriptDialogsEnabled, value); }

    /// <summary>Whether the user can open the engine's developer tools.</summary>
    public bool AreDevToolsEnabled { get => _areDevToolsEnabled; set => Set(ref _areDevToolsEnabled, value); }

    /// <summary>Whether the engine shows its own context menu.</summary>
    public bool AreDefaultContextMenusEnabled { get => _areDefaultContextMenusEnabled; set => Set(ref _areDefaultContextMenusEnabled, value); }

    /// <summary>Whether the user can zoom the page (Ctrl with the wheel, pinch).</summary>
    public bool IsZoomControlEnabled { get => _isZoomControlEnabled; set => Set(ref _isZoomControlEnabled, value); }

    /// <summary>Whether the page can use the objects of <see cref="CoreWebView2.AddHostObjectToScript"/>.</summary>
    public bool AreHostObjectsAllowed { get => _areHostObjectsAllowed; set => Set(ref _areHostObjectsAllowed, value); }

    /// <summary>The <c>User-Agent</c> header; empty for the engine's own.</summary>
    public string UserAgent
    {
        get => _userAgent;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_userAgent != value)
            {
                _userAgent = value;
                _changed();
            }
        }
    }

    private void Set(ref bool field, bool value)
    {
        if (field != value)
        {
            field = value;
            _changed();
        }
    }
}
