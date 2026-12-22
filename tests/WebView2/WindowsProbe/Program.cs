// Runs the WebView2 runtime of Windows through OpenAvalon.Web.WebView2.Core in a plain window and checks what it reports, against
// a web server on the same machine. One line a check; the exit code is the number of failures. No UI framework takes part, so
// it also shows that the backend works with NativeAOT: dotnet publish -r win-x64 -p:PublishAot=true.
using System.Collections.Concurrent;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Web.WebView2.Core;
using OpenAvalon.Web.WebView2.Core;

if (!OperatingSystem.IsWindows())
{
    Console.WriteLine("WINDOWSPROBE runs on Windows");
    return 1;
}

int failures = 0;

void Check(string name, bool passed, string? detail = null)
{
    if (!passed) failures++;
    Console.WriteLine($"WINDOWSPROBE {(passed ? "PASS" : "FAIL")} {name}{(passed || detail == null ? "" : " -> " + detail)}");
}

string folder = Directory.CreateTempSubdirectory("windowsprobe").FullName;
Exception? failure = MessageLoop.Run(async window =>
{
    CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(folder, "data"));
    Console.WriteLine("WINDOWSPROBE engine " + environment.BrowserVersionString);
    Check("version", environment.BrowserVersionString == CoreWebView2Environment.GetAvailableBrowserVersionString());
    CoreWebView2Controller controller = await environment.CreateCoreWebView2ControllerAsync(window);
    controller.Bounds = new Rectangle(10, 20, 500, 300);
    CoreWebView2 page = controller.CoreWebView2;
    using var server = new Server();
    var log = new List<string>();
    CoreWebView2NavigationCompletedEventArgs? completed = null;
    string? waited = null;
    page.NavigationStarting += (_, e) => log.Add("starting");
    page.SourceChanged += (_, _) => log.Add("source");
    page.ContentLoading += (_, _) => log.Add("loading");
    page.NavigationCompleted += (_, e) =>
    {
        log.Add("completed");
        waited = page.ExecuteScript("6 * 7");
        completed = e;
    };

    async Task Navigate(Action start)
    {
        log.Clear();
        completed = null;
        start();
        for (int i = 0; i < 500 && completed == null; i++) await Task.Delay(20);
        if (completed == null) throw new TimeoutException("The navigation did not end.");
    }

    await Navigate(() => page.Navigate(server.Url));
    Check("navigate", string.Join(" ", log) == "starting source loading completed" && completed is { IsSuccess: true, HttpStatusCode: 200 }, string.Join(" ", log));
    Check("title", page.DocumentTitle == "Probe ü", page.DocumentTitle);
    Check("script waited for in a handler", waited == "42", waited);
    string size = await page.ExecuteScriptAsync("innerWidth + 'x' + innerHeight");
    Check("bounds", size == "\"500x300\"", size);
    controller.SetClip(new Rectangle(10, 20, 100, 50));
    size = await page.ExecuteScriptAsync("innerWidth + 'x' + innerHeight");
    Check("clipped, it keeps its size", size == "\"500x300\"", size);
    controller.SetClip(null);

    var messages = new List<string>();
    page.WebMessageReceived += (_, e) => messages.Add(e.WebMessageAsJson);
    await page.ExecuteScriptAsync("chrome.webview.addEventListener('message', e => chrome.webview.postMessage([e.data])); 0");
    page.PostWebMessageAsJson("""{"a":"é"}""");
    page.PostWebMessageAsString("ü");
    for (int i = 0; i < 200 && messages.Count < 2; i++) await Task.Delay(20);
    Check("messages both ways", string.Join(" ", messages) == """[{"a":"é"}] ["ü"]""", string.Join(" ", messages));

    await Navigate(() => page.NavigateWithWebResourceRequest(environment.CreateWebResourceRequest(
        server.Url + "echo", "POST", new MemoryStream("a=1"u8.ToArray()), "Content-Type: text/plain")));
    string echo = await page.ExecuteScriptAsync("document.body.textContent");
    Check("post", echo == "\"POST a=1\"", echo);

    page.Settings.AreDefaultScriptDialogsEnabled = false;
    page.ScriptDialogOpening += (_, e) =>
    {
        e.ResultText = "text";
        e.Accept();
    };
    await Navigate(page.Reload);
    string answers = await page.ExecuteScriptAsync("confirm('c') + ' ' + prompt('p', 'd')");
    Check("script dialogs", answers == "\"true text\"", answers);

    int zooms = 0;
    controller.ZoomFactorChanged += (_, _) => zooms++;
    controller.ZoomFactor = 1.5;
    await Task.Delay(300);
    size = await page.ExecuteScriptAsync("innerWidth");
    Check("zoom", zooms == 1 && size == "333", $"{zooms} {size}");
    controller.ZoomFactor = 1;

    await Features.RunAsync(environment, page, window, server.Url, folder, Check);

    bool thrown = false;
    Task<string> pending = page.ExecuteScriptAsync("1");
    controller.Close();
    try
    {
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
    }
    catch (InvalidOperationException)
    {
        thrown = true;
    }

    Check("a call that closing cut off ends", thrown);
});
if (failure != null) Check("no exception", false, failure.ToString());
for (int i = 0; i < 20; i++)
{
    try
    {
        Directory.Delete(folder, recursive: true);
        break;
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
    {
        Thread.Sleep(250); // the engine ends a little later
    }
}

Console.WriteLine($"WINDOWSPROBE done, {failures} failed");
return failures;

/// <summary>A thread with a window, the messages of the system and a place for continuations.</summary>
internal static partial class MessageLoop
{
    private const uint WsVisibleOverlapped = 0x10CF0000, WsClipChildren = 0x02000000, WmApp = 0x8000;

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        internal nint Window;
        internal uint Id;
        internal nint WParam, LParam;
        internal uint Time;
        internal int X, Y;
        internal uint Private;
    }

    [LibraryImport("user32", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowEx(uint exStyle, string className, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint window);

    [LibraryImport("user32", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out Message message, nint window, uint first, uint last);

    [LibraryImport("user32", EntryPoint = "DispatchMessageW")]
    private static partial nint DispatchMessage(in Message message);

    [LibraryImport("user32", EntryPoint = "PostThreadMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessage(uint thread, uint message, nint wParam, nint lParam);

    [LibraryImport("kernel32")]
    private static partial uint GetCurrentThreadId();

    private sealed class Context(uint thread) : SynchronizationContext
    {
        internal ConcurrentQueue<(SendOrPostCallback Callback, object? State)> Posted { get; } = new();

        public override void Post(SendOrPostCallback callback, object? state)
        {
            Posted.Enqueue((callback, state));
            PostThreadMessage(thread, WmApp, 0, 0);
        }
    }

    /// <summary>Returns what ended the body, if it did not end well.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static Exception? Run(Func<nint, Task> body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var context = new Context(GetCurrentThreadId());
            SynchronizationContext.SetSynchronizationContext(context);
            nint window = CreateWindowEx(0, "STATIC", "WindowsProbe", WsVisibleOverlapped | WsClipChildren, 100, 100, 640, 480, 0, 0, 0, 0);
            Task? task = null;
            context.Post(_ =>
            {
                task = body(window);
                task.ContinueWith(_ => context.Post(_ => { }, null), TaskScheduler.Default);
            }, null);
            while (task?.IsCompleted != true && GetMessage(out Message message, 0, 0, 0) > 0)
            {
                DispatchMessage(message);
                while (context.Posted.TryDequeue(out var posted)) posted.Callback(posted.State);
            }

            failure = task?.Exception?.InnerException;
            DestroyWindow(window);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return failure;
    }
}

/// <summary>One page, some that show what they were sent, and a file.</summary>
internal sealed class Server : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    internal Server()
    {
        _listener.Start();
        Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/";
        _ = Task.Run(async () =>
        {
            try
            {
                while (true) _ = AnswerAsync(await _listener.AcceptTcpClientAsync());
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
            }
        });
    }

    internal string Url { get; }

    public void Dispose() => _listener.Stop();

    private static async Task AnswerAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                NetworkStream stream = client.GetStream();
                var buffer = new byte[16384];
                string text = string.Empty;
                int body;
                do
                {
                    int count = await stream.ReadAsync(buffer);
                    if (count == 0) return;
                    text += Encoding.Latin1.GetString(buffer, 0, count);
                    body = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                }
                while (body < 0 || (text.StartsWith("POST", StringComparison.Ordinal) && text.Length - body - 4 < 3));

                string Header(string name) => text[..body].Split("\r\n")
                    .FirstOrDefault(line => line.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))?[(name.Length + 1)..].Trim() ?? "";
                string path = text.Split(' ', 3)[1];
                byte[] content = path == "/file" ? new byte[100000] : Encoding.UTF8.GetBytes(path switch
                {
                    "/echo" => text[..text.IndexOf(' ')] + " " + text[(body + 4)..],
                    "/cookie" => Header("Cookie"),
                    "/header" => Header("X-Host"),
                    _ => "<title>Probe ü</title>",
                });
                string type = path == "/file"
                    ? "application/octet-stream\r\nContent-Disposition: attachment; filename=probe.bin"
                    : "text/html; charset=utf-8";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: {type}\r\nContent-Length: {content.Length}\r\nConnection: close\r\n\r\n"));
                for (int start = 0; start < content.Length; start += 25000)
                {
                    await stream.WriteAsync(content.AsMemory(start, Math.Min(25000, content.Length - start)));
                    if (path == "/file") await Task.Delay(300); // long enough to report how far it is
                }
            }
            catch (IOException)
            {
                // The browser closes connections it opened ahead.
            }
        }
    }
}
