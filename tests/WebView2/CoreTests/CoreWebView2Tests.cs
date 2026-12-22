using System.Drawing;
using OpenAvalon.Web.WebView2.Core.Backends;
using Microsoft.Web.WebView2.Core;
using Xunit;

namespace OpenAvalon.Web.WebView2.Core.Tests;

// One at a time: the backend factory is a process-wide registration.
[Collection("backend")]
public sealed class CoreWebView2Tests : IDisposable
{
    private readonly FakeFactory _factory = new();
    private readonly IWebViewBackendFactory? _previous;

    public CoreWebView2Tests() => _previous = WebViewBackends.Register(_factory);

    public void Dispose() => WebViewBackends.Register(_previous);

    private async Task<(CoreWebView2Controller Controller, FakeBackend Backend)> CreateAsync()
    {
        CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync();
        CoreWebView2Controller controller = await environment.CreateCoreWebView2ControllerAsync(1);
        return (controller, _factory.Last!);
    }

    [Fact]
    public async Task WithoutARegisteredBackendThePlatformDecides()
    {
        WebViewBackends.Register(null);
        if (OperatingSystem.IsMacOS())
        {
            // The platform's own backend steps in.
            Assert.StartsWith("WebKit", (await CoreWebView2Environment.CreateAsync()).BrowserVersionString);
            return;
        }

        if (OperatingSystem.IsWindows() && WebViewBackends.Current is { } windows)
        {
            // The WebView2 runtime of the system, where it is installed.
            string? version = null;
            try
            {
                version = windows.BrowserVersionString;
            }
            catch (PlatformNotSupportedException)
            {
            }

            if (version != null)
            {
                Assert.True(Version.TryParse(version, out _), version);
                Assert.Equal(version, (await CoreWebView2Environment.CreateAsync()).BrowserVersionString);
                await Assert.ThrowsAsync<PlatformNotSupportedException>(() => CoreWebView2Environment.CreateAsync(AppContext.BaseDirectory));
                return;
            }
        }

        await Assert.ThrowsAsync<PlatformNotSupportedException>(() => CoreWebView2Environment.CreateAsync());
    }

    [Fact]
    public async Task TheEnvironmentReportsTheEngineAndRefusesNoParent()
    {
        CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(userDataFolder: "/data");
        Assert.Equal("Fake 1.0", environment.BrowserVersionString);
        Assert.Equal("/data", environment.UserDataFolder);
        await Assert.ThrowsAsync<ArgumentException>(() => environment.CreateCoreWebView2ControllerAsync(0));
        await environment.CreateCoreWebView2ControllerAsync(7);
        Assert.Equal(new WebViewBackendRequest(7, "/data", null), _factory.LastRequest);
    }

    [Fact]
    public async Task ANavigationRaisesItsEventsInOrderWithOneId()
    {
        var (controller, backend) = await CreateAsync();
        CoreWebView2 webView = controller.CoreWebView2;
        var log = new List<string>();
        webView.NavigationStarting += (_, e) => log.Add($"starting {e.NavigationId} {e.Uri}");
        webView.SourceChanged += (_, e) => log.Add($"source {e.IsNewDocument}");
        webView.ContentLoading += (_, e) => log.Add($"loading {e.NavigationId}");
        webView.DocumentTitleChanged += (_, _) => log.Add("title " + webView.DocumentTitle);
        webView.HistoryChanged += (_, _) => log.Add("history");
        webView.NavigationCompleted += (_, e) => log.Add($"completed {e.NavigationId} {e.IsSuccess} {e.HttpStatusCode}");

        webView.Navigate("https://example.test/a");

        Assert.Equal(
            ["starting 1 https://example.test/a", "source True", "loading 1", "history", "title a", "completed 1 True 200"], log);
        Assert.Equal("https://example.test/a", webView.Source);
    }

    [Fact]
    public async Task ACancelledNavigationLoadsNothing()
    {
        var (controller, backend) = await CreateAsync();
        CoreWebView2 webView = controller.CoreWebView2;
        webView.NavigationStarting += (_, e) => e.Cancel = e.Uri.EndsWith("/blocked", StringComparison.Ordinal);
        CoreWebView2NavigationCompletedEventArgs? completed = null;
        webView.NavigationCompleted += (_, e) => completed = e;

        webView.Navigate("https://example.test/blocked");

        Assert.Equal("about:blank", webView.Source);
        Assert.NotNull(completed);
        Assert.False(completed.IsSuccess);
        Assert.Equal(CoreWebView2WebErrorStatus.OperationCanceled, completed.WebErrorStatus);
    }

    [Fact]
    public async Task NavigateTakesOnlyAbsoluteAddresses()
    {
        var (controller, _) = await CreateAsync();
        Assert.Throws<ArgumentException>(() => controller.CoreWebView2.Navigate("page.html"));
        Assert.Throws<ArgumentNullException>(() => controller.CoreWebView2.Navigate(null!));
    }

    [Fact]
    public async Task ScriptsGoToTheEngine()
    {
        var (controller, backend) = await CreateAsync();
        CoreWebView2 webView = controller.CoreWebView2;
        Assert.Equal("\"ran:1+1\"", await webView.ExecuteScriptAsync("1+1"));
        string id = await webView.AddScriptToExecuteOnDocumentCreatedAsync("init()");
        Assert.Equal(["init()"], backend.DocumentScripts.Values);
        webView.RemoveScriptToExecuteOnDocumentCreated(id);
        Assert.Empty(backend.DocumentScripts);
    }

    [Fact]
    public async Task MessagesToThePageAreJson()
    {
        var (controller, backend) = await CreateAsync();
        CoreWebView2 webView = controller.CoreWebView2;
        webView.PostWebMessageAsString("a \"quoted\" word");
        webView.PostWebMessageAsJson("{\"n\":1}");
        Assert.Equal(["\"a \\u0022quoted\\u0022 word\"", "{\"n\":1}"], backend.Posted);
        Assert.Throws<ArgumentException>(() => webView.PostWebMessageAsJson("{not json"));
    }

    [Fact]
    public async Task MessagesFromThePageArriveAsJsonAndAsAString()
    {
        var (controller, backend) = await CreateAsync();
        var received = new List<CoreWebView2WebMessageReceivedEventArgs>();
        controller.CoreWebView2.WebMessageReceived += (_, e) => received.Add(e);

        backend.Client.WebMessageReceived("https://example.test/", "\"hello\"");
        backend.Client.WebMessageReceived("https://example.test/", "{\"n\":1}");

        Assert.Equal("hello", received[0].TryGetWebMessageAsString());
        Assert.Equal("https://example.test/", received[0].Source);
        Assert.Equal("{\"n\":1}", received[1].WebMessageAsJson);
        Assert.Throws<ArgumentException>(() => received[1].TryGetWebMessageAsString());
    }

    [Fact]
    public async Task WithMessagesOffNothingCrossesEitherWay()
    {
        var (controller, backend) = await CreateAsync();
        CoreWebView2 webView = controller.CoreWebView2;
        int received = 0;
        webView.WebMessageReceived += (_, _) => received++;
        webView.Settings.IsWebMessageEnabled = false;

        backend.Client.WebMessageReceived("https://example.test/", "1");

        Assert.Equal(0, received);
        Assert.Throws<InvalidOperationException>(() => webView.PostWebMessageAsString("x"));
    }

    [Fact]
    public async Task SettingsReachTheEngineWhenCreatedAndWhenChanged()
    {
        var (controller, backend) = await CreateAsync();
        Assert.Equal(1, backend.SettingsApplied);
        controller.CoreWebView2.Settings.AreDevToolsEnabled = false;
        controller.CoreWebView2.Settings.AreDevToolsEnabled = false;
        controller.CoreWebView2.Settings.UserAgent = "Probe/1";
        Assert.Equal(3, backend.SettingsApplied);
    }

    [Fact]
    public async Task TheViewMovesToAnotherParentAndAnswersAScriptAtOnce()
    {
        var (controller, backend) = await CreateAsync();
        IntPtr first = controller.ParentWindow;
        controller.ParentWindow = first;
        Assert.Equal(0, backend.Parent);
        controller.ParentWindow = first + 1;
        Assert.Equal(first + 1, backend.Parent);
        Assert.Equal(first + 1, controller.ParentWindow);
        Assert.Throws<ArgumentException>(() => controller.ParentWindow = IntPtr.Zero);
        Assert.Equal("\"ran:1+1\"", OpenAvalon.Web.WebView2.Core.CoreWebView2Extensions.ExecuteScript(controller.CoreWebView2, "1+1"));
        Assert.Equal(new Size(640, 480), OpenAvalon.Web.WebView2.Core.CoreWebView2Extensions.GetParentSize(controller));
    }

    [Fact]
    public async Task TheControllerPlacesShowsZoomsAndFocusesTheView()
    {
        var (controller, backend) = await CreateAsync();
        int zoomChanged = 0, gotFocus = 0, lostFocus = 0;
        controller.ZoomFactorChanged += (_, _) => zoomChanged++;
        controller.GotFocus += (_, _) => gotFocus++;
        controller.LostFocus += (_, _) => lostFocus++;

        controller.Bounds = new Rectangle(1, 2, 300, 200);
        controller.IsVisible = false;
        controller.ZoomFactor = 1.5;
        controller.ZoomFactor = 1.5;
        controller.MoveFocus(CoreWebView2MoveFocusReason.Next);
        backend.Client.FocusChanged(true);
        backend.Client.FocusChanged(false);

        Assert.Equal(new Rectangle(1, 2, 300, 200), backend.Bounds);
        Assert.False(backend.Visible);
        Assert.Equal(1.5, backend.Zoom);
        Assert.Equal(1, zoomChanged);
        Assert.Equal(CoreWebView2MoveFocusReason.Next, backend.Focus);
        Assert.Equal((1, 1), (gotFocus, lostFocus));
        Assert.Throws<ArgumentOutOfRangeException>(() => controller.ZoomFactor = 0);

        // A host without native views of its own clips the view and takes the keyboard back.
        controller.SetClip(new Rectangle(1, 2, 100, 50));
        Assert.Equal(new Rectangle(1, 2, 100, 50), backend.Clip);
        controller.SetClip(null);
        Assert.Null(backend.Clip);
        controller.ReleaseFocus();
        Assert.Equal(1, backend.Releases);

        // The user tabs out of the page: a handler that moves the focus says so.
        Assert.False(backend.Client.MoveFocusRequested(CoreWebView2MoveFocusReason.Next));
        CoreWebView2MoveFocusReason? asked = null;
        controller.MoveFocusRequested += (_, e) =>
        {
            asked = e.Reason;
            e.Handled = e.Reason == CoreWebView2MoveFocusReason.Previous;
        };
        Assert.False(backend.Client.MoveFocusRequested(CoreWebView2MoveFocusReason.Next));
        Assert.Equal(CoreWebView2MoveFocusReason.Next, asked);
        Assert.True(backend.Client.MoveFocusRequested(CoreWebView2MoveFocusReason.Previous));
        Assert.Equal(CoreWebView2MoveFocusReason.Previous, asked);
    }

    [Fact]
    public async Task ARequestCarriesItsMethodHeadersAndBody()
    {
        var (controller, backend) = await CreateAsync();
        CoreWebView2WebResourceRequest request = controller.CoreWebView2.Environment.CreateWebResourceRequest(
            "https://example.test/form", "POST", new MemoryStream([1, 2, 3]), "Content-Type: text/plain\r\nX-One: 1\r\nx-one: 2");
        Assert.Equal("2", request.Headers.GetHeader("X-ONE"));
        request.Headers.RemoveHeader("content-type");
        request.Headers.SetHeader("X-Two", "b");

        controller.CoreWebView2.NavigateWithWebResourceRequest(request);

        Assert.Equal(("https://example.test/form", "POST", "X-One=2;X-Two=b"), (backend.Request!.Value.Uri, backend.Request.Value.Method, backend.Request.Value.Headers));
        Assert.Equal([1, 2, 3], backend.Request.Value.Body);
        Assert.Throws<KeyNotFoundException>(() => request.Headers.GetHeader("Content-Type"));
    }

    [Fact]
    public async Task TheHostAnswersScriptDialogs()
    {
        var (controller, backend) = await CreateAsync();
        CoreWebView2 webView = controller.CoreWebView2;
        Assert.Null(backend.Client.ScriptDialogOpening("https://example.test/", CoreWebView2ScriptDialogKind.Confirm, "sure?", ""));

        webView.ScriptDialogOpening += (_, e) =>
        {
            if (e.Message != "no") e.Accept();
            if (e.Kind == CoreWebView2ScriptDialogKind.Prompt) e.ResultText = e.DefaultText + "!";
        };

        Assert.Equal("", backend.Client.ScriptDialogOpening("https://example.test/", CoreWebView2ScriptDialogKind.Confirm, "sure?", ""));
        Assert.Equal("d!", backend.Client.ScriptDialogOpening("https://example.test/", CoreWebView2ScriptDialogKind.Prompt, "name", "d"));
        Assert.Null(backend.Client.ScriptDialogOpening("https://example.test/", CoreWebView2ScriptDialogKind.Prompt, "no", "d"));
    }

    [Fact]
    public async Task TheHostMayTakeANewWindow()
    {
        var (controller, backend) = await CreateAsync();
        Assert.False(backend.Client.NewWindowRequested("https://example.test/new", true));
        controller.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = e.IsUserInitiated;
        Assert.True(backend.Client.NewWindowRequested("https://example.test/new", true));
        Assert.False(backend.Client.NewWindowRequested("https://example.test/new", false));
    }

    [Fact]
    public async Task ABackendWithoutAFeatureSaysSo()
    {
        var (controller, backend) = await CreateAsync();
        CoreWebView2 webView = controller.CoreWebView2;
        Assert.Throws<PlatformNotSupportedException>(() => webView.CookieManager);
        Assert.Throws<PlatformNotSupportedException>(() => webView.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All));
        Assert.Throws<PlatformNotSupportedException>(() => webView.AddHostObjectToScript("host", new object()));
        bool refused = false;
        webView.NewWindowRequested += (_, e) =>
        {
            Assert.Throws<PlatformNotSupportedException>(() => e.NewWindow = webView);
            refused = true;
        };
        backend.Client.NewWindowRequested("https://example.test/new", true);
        Assert.True(refused);
    }

    [Fact]
    public async Task ADeferralPutsTheAnswerOff()
    {
        var (controller, backend) = await CreateAsync();
        var deferrals = new List<CoreWebView2Deferral>();
        controller.CoreWebView2.PermissionRequested += (_, e) => deferrals.Add(e.GetDeferral());
        controller.CoreWebView2.PermissionRequested += (_, e) => deferrals.Add(e.GetDeferral());
        var args = new CoreWebView2PermissionRequestedEventArgs("https://example.test/", CoreWebView2PermissionKind.Camera, true);
        backend.Client.PermissionRequested(args);
        int completed = 0;
        args.WhenCompleted(() => completed++);
        Assert.Throws<InvalidOperationException>(() => args.GetDeferral()); // too late
        deferrals[0].Complete();
        deferrals[0].Complete();
        Assert.Equal(0, completed);
        deferrals[1].Dispose();
        Assert.Equal(1, completed);
    }

    [Fact]
    public async Task TheZoomOfTheUserIsReportedOnceAndThatOfTheHostNotAgain()
    {
        var (controller, backend) = await CreateAsync();
        int changed = 0;
        controller.ZoomFactorChanged += (_, _) => changed++;
        controller.ZoomFactor = 1.5;
        backend.Client.ZoomFactorChanged(1.5);
        Assert.Equal(1, changed);
        backend.Client.ZoomFactorChanged(2);
        Assert.Equal((2, 2.0), (changed, controller.ZoomFactor));
    }

    [Fact]
    public async Task AClosedWebViewRefusesCalls()
    {
        var (controller, backend) = await CreateAsync();
        controller.Close();
        controller.Close();
        Assert.True(backend.Disposed);
        Assert.Throws<InvalidOperationException>(() => controller.CoreWebView2.Navigate("https://example.test/"));
        Assert.Throws<InvalidOperationException>(() => controller.IsVisible = true);
    }

    private sealed class FakeFactory : IWebViewBackendFactory
    {
        public FakeBackend? Last { get; private set; }

        public WebViewBackendRequest? LastRequest { get; private set; }

        public string BrowserVersionString => "Fake 1.0";

        public Task<IWebViewBackend> CreateAsync(WebViewBackendRequest request, IWebViewBackendClient client)
        {
            LastRequest = request;
            return Task.FromResult<IWebViewBackend>(Last = new FakeBackend(client));
        }
    }

    // An engine that loads every address at once; the title is the last segment of the address.
    private sealed class FakeBackend(IWebViewBackendClient client) : IWebViewBackend
    {
        private ulong _navigation;
        private int _script;

        public IWebViewBackendClient Client => client;
        public Dictionary<string, string> DocumentScripts { get; } = [];
        public List<string> Posted { get; } = [];
        public int SettingsApplied { get; private set; }
        public Rectangle Bounds { get; private set; }
        public bool Visible { get; private set; } = true;
        public double Zoom { get; private set; } = 1;
        public CoreWebView2MoveFocusReason? Focus { get; private set; }
        public bool Disposed { get; private set; }
        public string Source { get; private set; } = "about:blank";
        public string DocumentTitle { get; private set; } = string.Empty;
        public bool CanGoBack => false;
        public bool CanGoForward => false;

        public void Navigate(string uri)
        {
            ulong id = ++_navigation;
            if (client.NavigationStarting(id, uri, isUserInitiated: false, isRedirected: false))
            {
                client.NavigationCompleted(id, false, 0, CoreWebView2WebErrorStatus.OperationCanceled);
                return;
            }

            Source = uri;
            client.SourceChanged(isNewDocument: true);
            client.ContentLoading(id, isErrorPage: false);
            client.HistoryChanged();
            DocumentTitle = uri[(uri.LastIndexOf('/') + 1)..];
            client.DocumentTitleChanged();
            client.NavigationCompleted(id, true, 200, CoreWebView2WebErrorStatus.Unknown);
        }

        public (string Uri, string Method, string Headers, byte[]? Body)? Request { get; private set; }

        public void Navigate(string uri, string method, IReadOnlyList<KeyValuePair<string, string>> headers, byte[]? body)
        {
            Request = (uri, method, string.Join(";", headers.Select(h => h.Key + "=" + h.Value)), body);
            Navigate(uri);
        }

        public void NavigateToString(string html) => Navigate("about:blank");
        public void Reload() => Navigate(Source);
        public void Stop() { }
        public void GoBack() { }
        public void GoForward() { }
        public Task<string> ExecuteScriptAsync(string script) => Task.FromResult($"\"ran:{script}\"");

        public Task<string> AddDocumentCreatedScriptAsync(string script)
        {
            string id = (++_script).ToString();
            DocumentScripts.Add(id, script);
            return Task.FromResult(id);
        }

        public void RemoveDocumentCreatedScript(string id) => DocumentScripts.Remove(id);
        public void PostWebMessage(string json) => Posted.Add(json);
        public void ApplySettings(CoreWebView2Settings settings) => SettingsApplied++;
        public void SetBounds(Rectangle bounds) => Bounds = bounds;
        public void SetVisible(bool visible) => Visible = visible;
        public void SetZoomFactor(double zoomFactor) => Zoom = zoomFactor;
        public nint Parent { get; private set; }
        public void SetParent(nint parentView) => Parent = parentView;
        public Size GetParentSize() => new(640, 480);
        public void RunEventsUntil(Task task) => task.Wait();
        public void MoveFocus(CoreWebView2MoveFocusReason reason) => Focus = reason;

        public Rectangle? Clip { get; private set; }

        public int Releases { get; private set; }

        public void SetClip(Rectangle? clip) => Clip = clip;

        public void ReleaseFocus() => Releases++;
        public void Dispose() => Disposed = true;
    }
}
