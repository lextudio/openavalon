namespace OpenAvalon.Web.WebView2.Core;

/// <summary>
/// Whether the scripts of a page can use the objects of a type
/// (<see cref="Microsoft.Web.WebView2.Core.CoreWebView2.AddHostObjectToScript"/>), or a member of it. It says the same as
/// <c>[ComVisible]</c>, which WebView2 code has already, but which NativeAOT removes from the application: there, a type needs this
/// one, and so does a member that is to be hidden.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Field, Inherited = false)]
public sealed class HostObjectAttribute : Attribute
{
    /// <summary>Makes it visible, or hides it.</summary>
    public HostObjectAttribute(bool isVisible = true) => IsVisible = isVisible;

    /// <summary>Whether a page can use it.</summary>
    public bool IsVisible { get; }
}
