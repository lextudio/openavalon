using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("browser")]

// The runtime of a page ends the program here, unless openavalon_threads.c takes the call.
Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
Console.WriteLine("priority set");

// Four rows of random programs. A program enters the runtime from a promise of the page, makes nested calls that wait, throw, catch
// and allocate, and checks that what it kept on the stack is still there after a wait. The next one of its row starts a few microtasks
// after its end, while calls of the other rows are about to go on.
int first = int.Parse(args[0]), count = int.Parse(args[1]);
await Task.WhenAll(Enumerable.Range(0, 4).Select(row => Page.RunRowAsync(first + row * (count / 4), count / 4)));
bool refused = await Page.IsRefusedAsync();
Console.WriteLine($"PAGEWAIT {(refused && Page.Waits > 0 && Page.MostAtOnce > 1 ? "PASS" : "FAIL")} {count} programs, {Page.Waits} waits, {Page.MostAtOnce} at once");

internal static partial class Page
{
    private static int s_atOnce;
    public static int Waits, MostAtOnce;

    [DllImport("openavalon_wait", EntryPoint = "openavalon_wait_for_frame")]
    private static extern void WaitForFrame();

    [DllImport("openavalon_wait", EntryPoint = "openavalon_cannot_wait")]
    private static extern int CannotWait();

    [JSImport("globalThis.callNow")]
    private static partial void CallNow([JSMarshalAs<JSType.Function>] Action action);

    /// <summary>Two calls that cannot wait are told so, and nothing of that is left afterwards.</summary>
    public static async Task<bool> IsRefusedAsync()
    {
        int before = CannotWait(), inJavaScript = 0;
        CallNow(() => inJavaScript = CannotWait());
        var due = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timer = new Timer(_ => due.SetResult(CannotWait()), null, 1, Timeout.Infinite);
        int inTimer = await due.Task.ConfigureAwait(false), after = CannotWait();
        Console.WriteLine($"cannot wait: {before} before, {inJavaScript} in a JavaScript function, {inTimer} in a timer, {after} after");
        return (before, inJavaScript, inTimer, after) == (0, 1, 2, 0);
    }

    [JSImport("globalThis.nextTurn")]
    private static partial Task NextTurn(int microtasks);

    public static async Task RunRowAsync(int first, int count)
    {
        for (int seed = first; seed < first + count; seed++)
        {
            // Not back through a synchronization context, as the page host waits for its frames.
            await NextTurn(seed % 8).ConfigureAwait(false);
            try { Call(new Random(seed), 7); }
            catch (FormatException) { }
            GC.Collect(0);
        }
    }

    private static int Call(Random random, int depth)
    {
        if (depth == 0) return 0;
        long kept = random.NextInt64();
        object text = kept.ToString();
        int result = 1;
        switch (random.Next(6))
        {
            case 0:
                Wait(random.Next(1, 4));
                break;
            case 1:
                Wait(1);
                if (random.Next(3) == 0) throw new FormatException("thrown after a wait");
                break;
            case 2:
                try { result += Call(random, depth - 1); }
                catch (FormatException) { result++; }
                break;
            case 3:
                try { result += Call(random, depth - 1); }
                finally { Wait(1); }
                break;
            case 4:
                result += Enumerable.Range(0, 2).Select(_ => Call(random, depth - 1)).Sum();
                break;
            default:
                result += Call(random, depth - 1);
                break;
        }
        if (!text.Equals(kept.ToString())) throw new InvalidOperationException("The stack changed during a wait.");
        return result;
    }

    private static void Wait(int frames)
    {
        Waits++;
        MostAtOnce = Math.Max(MostAtOnce, ++s_atOnce);
        while (frames-- > 0) WaitForFrame();
        s_atOnce--;
    }
}
