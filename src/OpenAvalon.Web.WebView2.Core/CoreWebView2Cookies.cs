using OpenAvalon.Web.WebView2.Core.Backends;

namespace Microsoft.Web.WebView2.Core
{
    /// <summary>With which requests from other sites a cookie is sent.</summary>
    public enum CoreWebView2CookieSameSiteKind
    {
        /// <summary>With all; the cookie has to be secure.</summary>
        None = 0,
        /// <summary>When the user goes to the site.</summary>
        Lax = 1,
        /// <summary>With none.</summary>
        Strict = 2,
    }

    /// <summary>A cookie. A change reaches the engine with <see cref="CoreWebView2CookieManager.AddOrUpdateCookie"/>.</summary>
    public class CoreWebView2Cookie
    {
        /// <summary>Makes a cookie; <see cref="CoreWebView2CookieManager.CreateCookie"/> and backends do.</summary>
        public CoreWebView2Cookie(string name, string value, string domain, string path)
        {
            ArgumentException.ThrowIfNullOrEmpty(name);
            ArgumentNullException.ThrowIfNull(value);
            ArgumentException.ThrowIfNullOrEmpty(domain);
            ArgumentException.ThrowIfNullOrEmpty(path);
            Name = name;
            Value = value;
            Domain = domain;
            Path = path;
        }

        /// <summary>The name.</summary>
        public string Name { get; }

        /// <summary>The value.</summary>
        public string Value { get; set; }

        /// <summary>The host it is for; with a dot in front also the hosts below it.</summary>
        public string Domain { get; }

        /// <summary>The path it is for.</summary>
        public string Path { get; }

        /// <summary>When it ends; <see cref="DateTime.MinValue"/> for a cookie of the session.</summary>
        public DateTime Expires { get; set; }

        /// <summary>Whether it goes when the application ends.</summary>
        public bool IsSession => Expires == DateTime.MinValue;

        /// <summary>Whether scripts cannot read it.</summary>
        public bool IsHttpOnly { get; set; }

        /// <summary>Whether it is sent over https only.</summary>
        public bool IsSecure { get; set; }

        /// <summary>With which requests from other sites it is sent.</summary>
        public CoreWebView2CookieSameSiteKind SameSite { get; set; } = CoreWebView2CookieSameSiteKind.Lax;

        /// <summary>The same as a <see cref="System.Net.Cookie"/>.</summary>
        public System.Net.Cookie ToSystemNetCookie() =>
            new(Name, Value, Path, Domain) { Expires = Expires, HttpOnly = IsHttpOnly, Secure = IsSecure };
    }

    /// <summary>The cookies of a web view, which it shares with all of the same user data.</summary>
    public class CoreWebView2CookieManager
    {
        private readonly IWebViewCookies _cookies;

        internal CoreWebView2CookieManager(IWebViewCookies cookies) => _cookies = cookies;

        /// <summary>Makes a cookie of the session. It is not set yet.</summary>
        public CoreWebView2Cookie CreateCookie(string name, string value, string domain, string path) => new(name, value, domain, path);

        /// <summary>Makes a cookie from a <see cref="System.Net.Cookie"/>. It is not set yet.</summary>
        public CoreWebView2Cookie CreateCookieWithSystemNetCookie(System.Net.Cookie systemNetCookie)
        {
            ArgumentNullException.ThrowIfNull(systemNetCookie);
            return new(systemNetCookie.Name, systemNetCookie.Value, systemNetCookie.Domain, systemNetCookie.Path)
            {
                Expires = systemNetCookie.Expires,
                IsHttpOnly = systemNetCookie.HttpOnly,
                IsSecure = systemNetCookie.Secure,
            };
        }

        /// <summary>Makes a copy.</summary>
        public CoreWebView2Cookie CopyCookie(CoreWebView2Cookie cookie)
        {
            ArgumentNullException.ThrowIfNull(cookie);
            return new(cookie.Name, cookie.Value, cookie.Domain, cookie.Path)
            {
                Expires = cookie.Expires,
                IsHttpOnly = cookie.IsHttpOnly,
                IsSecure = cookie.IsSecure,
                SameSite = cookie.SameSite,
            };
        }

        /// <summary>The cookies that are sent to an address; all of them for null or an empty text.</summary>
        public Task<List<CoreWebView2Cookie>> GetCookiesAsync(string? uri) => _cookies.GetAsync(string.IsNullOrEmpty(uri) ? null : uri);

        /// <summary>Sets a cookie; one of the same name, domain and path is replaced.</summary>
        public void AddOrUpdateCookie(CoreWebView2Cookie cookie)
        {
            ArgumentNullException.ThrowIfNull(cookie);
            _cookies.Set(cookie);
        }

        /// <summary>Removes the cookie of the same name, domain and path.</summary>
        public void DeleteCookie(CoreWebView2Cookie cookie)
        {
            ArgumentNullException.ThrowIfNull(cookie);
            _cookies.Delete(cookie.Name, cookie.Domain, cookie.Path);
        }

        /// <summary>Removes the cookies of a name that are sent to an address.</summary>
        public void DeleteCookies(string name, string? uri)
        {
            ArgumentException.ThrowIfNullOrEmpty(name);
            _cookies.Delete(name, uri);
        }

        /// <summary>Removes the cookies of a name for a domain and a path.</summary>
        public void DeleteCookiesWithDomainAndPath(string name, string? domain, string? path)
        {
            ArgumentException.ThrowIfNullOrEmpty(name);
            _cookies.Delete(name, domain, path);
        }

        /// <summary>Removes all cookies of the user data.</summary>
        public void DeleteAllCookies() => _cookies.DeleteAll();
    }
}

namespace OpenAvalon.Web.WebView2.Core.Backends
{
    /// <summary>The cookies of a backend.</summary>
    public interface IWebViewCookies
    {
        /// <summary>The cookies sent to an address, or all for null.</summary>
        Task<List<Microsoft.Web.WebView2.Core.CoreWebView2Cookie>> GetAsync(string? uri);

        /// <summary>Sets or replaces a cookie.</summary>
        void Set(Microsoft.Web.WebView2.Core.CoreWebView2Cookie cookie);

        /// <summary>Removes the cookies of a name that are sent to an address.</summary>
        void Delete(string name, string? uri);

        /// <summary>Removes the cookies of a name for a domain and a path.</summary>
        void Delete(string name, string? domain, string? path);

        /// <summary>Removes all.</summary>
        void DeleteAll();
    }
}
