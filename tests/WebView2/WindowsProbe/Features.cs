using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Web.WebView2.Core;
using OpenAvalon.Web.WebView2.Core;

/// <summary>What the scripts get; NativeAOT keeps the members because of the attribute at its use.</summary>
[ComVisible(true)]
[HostObject]
public sealed class Calculator
{
    public string Name { get; set; } = "host ü";

    public Calculator? Inner { get; set; }

    [HostObject(false)]
    public string Secret => "secret";

    public object Hidden => new StringBuilder("not visible");

    public int[] Numbers => [1, 2, 3];

    public int Add(int a, int b) => a + b;

    public string Add(string a, string b) => a + "+" + b;

    public string Describe(double number, bool flag, string? text = "none") => FormattableString.Invariant($"{number} {flag} {text ?? "null"}");

    public int Sum(int[] numbers) => numbers.Sum();

    public string Path(string path) => path;

    public void Fail() => throw new InvalidOperationException("it failed");
}

/// <summary>Cookies, requests, permissions, downloads, objects of the host and new windows, on Windows and on macOS (MacProbe).</summary>
internal static class Features
{
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties, typeof(Calculator))]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The members of Calculator are kept.")]
    internal static async Task RunAsync(CoreWebView2Environment environment, CoreWebView2 page, nint window, string url, string folder, Action<string, bool, string?> check)
    {
        async Task Navigate(string address)
        {
            var done = new TaskCompletionSource();
            void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e) => done.TrySetResult();
            page.NavigationCompleted += Completed;
            page.Navigate(address);
            await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
            page.NavigationCompleted -= Completed;
        }

        // Runs an asynchronous script and gives what it returns.
        async Task<string> Ask(string script)
        {
            var answer = new TaskCompletionSource<string>();
            void Received(object? sender, CoreWebView2WebMessageReceivedEventArgs e) => answer.TrySetResult(e.WebMessageAsJson);
            page.WebMessageReceived += Received;
            await page.ExecuteScriptAsync($"(async () => {{ try {{ return await (async () => {{ {script} }})(); }} catch (e) {{ return 'error ' + e; }} }})().then(v => chrome.webview.postMessage(v === undefined ? null : v)); 0");
            string text;
            try
            {
                text = await answer.Task.WaitAsync(TimeSpan.FromSeconds(8));
            }
            catch (TimeoutException)
            {
                text = "no answer";
            }

            page.WebMessageReceived -= Received;
            return text;
        }

        await Navigate(url);

        // Cookies
        CoreWebView2CookieManager cookies = page.CookieManager;
        cookies.DeleteAllCookies();
        CoreWebView2Cookie cookie = cookies.CreateCookie("host", "1", "127.0.0.1", "/");
        cookie.IsHttpOnly = true;
        cookie.Expires = DateTime.Now.AddHours(1);
        cookies.AddOrUpdateCookie(cookie);
        await page.ExecuteScriptAsync("document.cookie = 'script=2'");
        List<CoreWebView2Cookie> all = await cookies.GetCookiesAsync(url);
        CoreWebView2Cookie? read = all.Find(c => c.Name == "host");
        check("cookies are read", all.Count == 2 && read is { Value: "1", IsHttpOnly: true, IsSession: false } && Math.Abs((read.Expires - cookie.Expires).TotalSeconds) < 2 &&
            all.Find(c => c.Name == "script") is { IsSession: true }, string.Join("; ", all.Select(c => $"{c.Name}={c.Value} {c.Expires} {c.IsHttpOnly}")));
        string sent = await Ask("return await (await fetch('/cookie')).text()");
        check("cookies are sent", sent is "\"host=1; script=2\"" or "\"script=2; host=1\"", sent);
        check("a script does not see an HttpOnly cookie", await page.ExecuteScriptAsync("document.cookie") == "\"script=2\"", null);
        cookies.DeleteCookie(cookie);
        cookies.DeleteCookies("script", url);
        for (int i = 0; i < 40; i++) // the engine deletes them a moment later
        {
            all = await cookies.GetCookiesAsync(null);
            if (all.Count == 0) break;
            await Task.Delay(50);
        }

        check("cookies are deleted", all.Count == 0, string.Join("; ", all.Select(c => $"{c.Name}={c.Value} {c.Domain} {c.Path}")));

        // Requests, which WKWebView does not show
        if (OperatingSystem.IsWindows()) await CheckRequests(environment, page, url, Ask, check);
        else
        {
            bool isRefused = false;
            try { page.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All); }
            catch (PlatformNotSupportedException) { isRefused = true; }
            check("requests are refused", isRefused, null);
        }

        // Permissions
        var asked = new List<string>();
        page.PermissionRequested += async (_, e) =>
        {
            asked.Add(e.PermissionKind.ToString());
            e.SavesInProfile = false;
            using CoreWebView2Deferral deferral = e.GetDeferral();
            await Task.Delay(50);
            e.State = e.PermissionKind == CoreWebView2PermissionKind.Geolocation ? CoreWebView2PermissionState.Deny : CoreWebView2PermissionState.Allow;
            e.Handled = true;
        };
        bool hasPlace = OperatingSystem.IsWindows() || OperatingSystem.IsMacOSVersionAtLeast(27);
        string place = !hasPlace ? "" : await Ask("return await new Promise(r => navigator.geolocation.getCurrentPosition(() => r('place'), e => r(e.code)))");
        if (hasPlace) check("a permission is denied", place == "1" && asked.Contains("Geolocation"), place + " " + string.Join(",", asked));
        if (OperatingSystem.IsMacOS())
        {
            string media = await Ask("const s = await navigator.mediaDevices.getUserMedia({ audio: true, video: true }); const n = s.getTracks().length; s.getTracks().forEach(t => t.stop()); return n");
            check("permissions for camera and microphone", media == "2" && asked.Contains("Camera") && asked.Contains("Microphone"), media + " " + string.Join(",", asked));
        }

        string notify = !OperatingSystem.IsWindows() ? "" : await Ask("return await Notification.requestPermission()");
        if (OperatingSystem.IsWindows()) check("a permission is allowed", notify == "\"granted\"" && asked.Contains("Notifications"), notify + " " + string.Join(",", asked));

        // Downloads
        string path = System.IO.Path.Combine(folder, "chosen name.bin");
        CoreWebView2DownloadOperation? operation = null;
        var ended = new TaskCompletionSource();
        bool refuse = false;
        int received = 0;
        page.DownloadStarting += (_, e) =>
        {
            e.Cancel = refuse;
            e.ResultFilePath = path;
            e.Handled = true;
            operation = e.DownloadOperation;
            operation.BytesReceivedChanged += (_, _) => received++;
            operation.StateChanged += (o, _) =>
            {
                if (((CoreWebView2DownloadOperation)o!).State != CoreWebView2DownloadState.InProgress) ended.TrySetResult();
            };
        };
        await page.ExecuteScriptAsync("location.href = '/file'; 0");
        await Task.WhenAny(ended.Task, Task.Delay(8000));
        check("a download", operation is { State: CoreWebView2DownloadState.Completed, MimeType: "application/octet-stream", TotalBytesToReceive: 100000, BytesReceived: 100000 } &&
            File.Exists(path) && new FileInfo(path).Length == 100000 && operation.ResultFilePath == path && received > 0,
            $"{operation?.State} {operation?.InterruptReason} {operation?.TotalBytesToReceive} {operation?.BytesReceived} {operation?.ResultFilePath} {received}");
        refuse = true;
        path = System.IO.Path.Combine(folder, "refused.bin");
        operation = null;
        await page.ExecuteScriptAsync("location.href = '/file'; 0");
        for (int i = 0; i < 100 && operation == null; i++) await Task.Delay(20);
        await Task.Delay(500);
        check("a download is refused", operation != null && !File.Exists(path), operation?.State.ToString());

        // Objects of the host
        page.AddHostObjectToScript("calc", new Calculator { Inner = new Calculator { Name = "inner" } });
        async Task Host(string name, string script, string expected)
        {
            string value = await Ask("const calc = chrome.webview.hostObjects.calc, sync = chrome.webview.hostObjects.sync.calc; " + script);
            check("host object: " + name, value == expected, value);
        }

        await Host("property", "return await calc.Name", "\"host ü\"");
        await Host("method", "return await calc.Add(2, 3)", "5");
        await Host("overload", "return await calc.Add('a', 'b')", "\"a+b\"");
        await Host("optional parameter", "return [await calc.Describe(1.5, true), await calc.Describe(2, false, null)]", """["1.5 True none","2 False null"]""");
        await Host("at once", "return sync.Add(20, 22) + sync.Name", "\"42host ü\"");
        await Host("property is set", "sync.Name = 'new'; return sync.Name", "\"new\"");
        await Host("object in it", "return await calc.Inner.Name", "\"inner\"");
        await Host("arrays", "return [await calc.Sum([1, 2, 3]), Array.from(await calc.Numbers)]", "[6,[1,2,3]]");
        await Host("exception", "try { await calc.Fail(); return 'none' } catch (e) { return String(e.message || e).includes('it failed') }", "true");
        await Host("wrong argument", "try { return ['took', await calc.Sum('x')] } catch (e) { return 'refused' }", "\"refused\"");
        await Host("type that is not visible", "try { return ['took', String(await calc.Hidden)] } catch (e) { return 'refused' }", "\"refused\"");
        await Host("hidden member", "try { const v = await calc.Secret; return v === 'secret' ? 'took' : 'refused' } catch (e) { return 'refused' }", "\"refused\"");
        await Host("GetType is out of reach", "try { const t = await calc.GetType(); return ['took', String(await t.FullName)] } catch (e) { return 'refused' }", "\"refused\"");
        bool thrown = false;
        try
        {
            page.AddHostObjectToScript("no", new StringBuilder());
        }
        catch (ArgumentException)
        {
            thrown = true;
        }

        check("host object: only visible types", thrown, null);
        page.RemoveHostObjectFromScript("calc");
        string gone = await Ask("try { return ['took', await chrome.webview.hostObjects.calc.Name] } catch (e) { return 'refused' }");
        check("host object: taken back", gone == "\"refused\"", gone);

        // New windows
        CoreWebView2Controller? second = null;
        uint width = 0;
        List<string>? shown = null;
        var closing = new TaskCompletionSource();
        page.NewWindowRequested += async (_, e) =>
        {
            width = e.WindowFeatures.Width;
            using CoreWebView2Deferral deferral = e.GetDeferral();
            second = await environment.CreateCoreWebView2ControllerAsync(window);
            second.Bounds = new Rectangle(0, 0, 200, 100);
            if (shown != null)
            {
                await second.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("window.mark = 7");
                second.CoreWebView2.NavigationStarting += (_, starting) => shown.Add("starting " + new Uri(starting.Uri).AbsolutePath);
                second.CoreWebView2.NavigationCompleted += (_, completed) => shown.Add("completed " + completed.IsSuccess);
            }

            second.CoreWebView2.WindowCloseRequested += (_, _) => closing.TrySetResult();
            e.NewWindow = second.CoreWebView2;
        };
        string opened = await Ask("""
            window.other = window.open('about:blank', 'second', 'width=320,height=200');
            if (!other) return 'no window';
            other.document.title = 'from the opener';
            return other.opener === window;
            """);
        check("window.open gets the other web view", opened == "true" && width == 320, opened + " " + width);
        for (int i = 0; i < 100 && second?.CoreWebView2.DocumentTitle != "from the opener"; i++) await Task.Delay(20);
        check("the two pages know each other", second?.CoreWebView2.DocumentTitle == "from the opener", second?.CoreWebView2.DocumentTitle);
        await page.ExecuteScriptAsync("other.close(); 0");
        check("window.close", await Task.WhenAny(closing.Task, Task.Delay(5000)) == closing.Task, null);
        second?.Close();
        if (OperatingSystem.IsWindows()) return;

        // A page in the new window, also from a link: here the web view takes over one that exists already.
        foreach ((string name, string script) in new[]
        {
            ("window.open", "window.other = window.open('/cookie', 'third'); 0"),
            ("a link", "document.body.insertAdjacentHTML('beforeend', '<a id=l target=_blank href=/cookie>x</a>'); document.getElementById('l').click()"),
        })
        {
            shown = [];
            second = null;
            await page.ExecuteScriptAsync(script);
            for (int i = 0; i < 200 && shown.Count < 2; i++) await Task.Delay(20);
            string mark = second == null ? "no window" : await second.CoreWebView2.ExecuteScriptAsync("[location.pathname, window.mark, window.opener !== null, typeof chrome.webview.postMessage]");
            string expected = $"""["/cookie",7,{(name == "a link" ? "false" : "true")},"function"]""";
            check("a page in the new window of " + name, string.Join("; ", shown) == "starting /cookie; completed True" && mark == expected, string.Join("; ", shown) + " " + mark);
            second?.Close();
        }
    }

    private static async Task CheckRequests(CoreWebView2Environment environment, CoreWebView2 page, string url, Func<string, Task<string>> ask, Action<string, bool, string?> check)
    {
        string? seen = null;
        page.AddWebResourceRequestedFilter(url + "made/*", CoreWebView2WebResourceContext.All);
        page.AddWebResourceRequestedFilter(url + "header", CoreWebView2WebResourceContext.All);
        async void Requested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            if (e.Request.Uri.EndsWith("/header", StringComparison.Ordinal))
            {
                e.Request.Headers.SetHeader("X-Host", "set by the host");
                return;
            }

            seen = $"{e.Request.Method} {(e.Request.Content == null ? "" : new StreamReader(e.Request.Content).ReadToEnd())} {e.ResourceContext}";
            using CoreWebView2Deferral deferral = e.GetDeferral();
            await Task.Delay(50);
            e.Response = environment.CreateWebResourceResponse(new MemoryStream("made ü"u8.ToArray()), 201, "Made", "Content-Type: text/plain; charset=utf-8\r\nX-Made: yes");
        }

        page.WebResourceRequested += Requested;
        string made = await ask("const r = await fetch('/made/x', { method: 'POST', body: 'sent' }); return [r.status, r.statusText, r.headers.get('X-Made'), await r.text()]");
        check("the host answers a request", made == """[201,"Made","yes","made ü"]""", made);
        check("the host sees the request", seen is "POST sent Fetch" or "POST sent XmlHttpRequest", seen);
        string header = await ask("return await (await fetch('/header')).text()");
        check("the host changes a request", header == "\"set by the host\"", header);
        page.RemoveWebResourceRequestedFilter(url + "header", CoreWebView2WebResourceContext.All);
        header = await ask("return await (await fetch('/header')).text()");
        check("a filter is taken back", header == "\"\"", header);
    }
}
