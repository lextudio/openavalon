using System.Diagnostics;
using System.Diagnostics.Tracing;

namespace FramePacing;

/// <summary>One presented frame: its window, when it was presented, and the refresh it is for (period 0: unknown).</summary>
internal readonly record struct Frame(long Window, long Time, long Period, long Refresh);

/// <summary>Reads the renderer's own trace events, as the DevFlow Inspector does.</summary>
internal sealed class FrameLog : EventListener
{
    private const string Source = "OpenAvalon-WPF-Composition";
    private readonly object _gate = new();
    private readonly List<Frame> _frames = [];

    /// <summary>The frames presented while <paramref name="time"/> passes.</summary>
    public async Task<List<Frame>> Watch(TimeSpan time)
    {
        lock (_gate)
            _frames.Clear();
        await Task.Delay(time);
        lock (_gate)
            return [.. _frames];
    }

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name == Source)
            EnableEvents(source, EventLevel.Informational, (EventKeywords)0x1002);
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        lock (_gate)
        {
            if (e.EventId == 11035 && e.Payload is [long window, ..])
                _frames.Add(new(window, Stopwatch.GetTimestamp(), 0, 0));
            else if (e.EventId == 20001 && e.Payload is [long target, _, long period, long refresh, ..] && _frames.FindLastIndex(frame => frame.Window == target) is >= 0 and var last)
                _frames[last] = _frames[last] with { Period = period, Refresh = refresh };
        }
    }
}
