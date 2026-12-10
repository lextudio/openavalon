using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ProGPU.Wpf.Interop;

namespace XsgApp;

/// <summary>
/// XSG_MEDIA=1 (iOS: SIMCTL_CHILD_XSG_MEDIA=1; desktop: the window's content) plays a two-second tone this probe writes to the
/// temporary folder; XSG_MEDIA=&lt;path&gt; plays that sound or video file. A MediaElement plays it, half a second after it has
/// opened it seeks to one second, and the log shows its duration, size, position and end. When it has ended, the tone is played
/// once more by a SoundPlayerAction, and a video by a MediaPlayer that a VideoDrawing shows. Android: adb shell setprop
/// debug.mono.env XSG_MEDIA=&lt;path&gt;, at most 50 characters in all, or the .NET runtime aborts; the app must be able to read the file.
/// </summary>
internal static class MediaProbe
{
    public static string? Requested => Environment.GetEnvironmentVariable("XSG_MEDIA") is { Length: > 0 } value ? value : null;

    public static void Show(Window owner) =>
        new Window { Title = "Media", Owner = owner, Width = 340, SizeToContent = SizeToContent.Height, Content = CreatePanel() }.Show();

    public static FrameworkElement CreatePanel()
    {
        string path = Requested is { } value && value != "1" ? value : WriteTone();
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        var media = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Height = 170 };
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = Path.GetFileName(path), FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(new Border { Background = Brushes.Gray, Child = media });
        panel.Children.Add(status);

        void Log(string text)
        {
            status.Text = text;
            Console.WriteLine("[Xsg] media " + text);
        }

        int ticks = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            if (++ticks == 2)
            {
                media.Position = TimeSpan.FromSeconds(1);
                Log("seek to 1 s");
                return;
            }
            Log(FormattableString.Invariant($"position {media.Position.TotalSeconds:0.00} s"));
        };
        media.MediaOpened += (_, _) =>
        {
            Log($"opened duration={media.NaturalDuration} size={media.NaturalVideoWidth}x{media.NaturalVideoHeight} audio={media.HasAudio} video={media.HasVideo}");
            timer.Start();
        };
        media.MediaEnded += (_, _) =>
        {
            timer.Stop();
            Log(FormattableString.Invariant($"ended at {media.Position.TotalSeconds:0.00} s"));
            if (media.HasVideo) ShowDrawing(panel, media, path);
            else PlayAction(panel, path);
        };
        media.MediaFailed += (_, e) => { timer.Stop(); Log("failed: " + e.ErrorException); };
        panel.Loaded += (_, _) => { media.Source = new Uri(path); media.Play(); };
        return panel;
    }

    private static void ShowDrawing(Panel panel, MediaElement media, string path)
    {
        var player = new System.Windows.Media.MediaPlayer(); // iOS has a namespace of that name
        var drawing = new VideoDrawing { Player = player, Rect = new Rect(0, 0, media.NaturalVideoWidth, media.NaturalVideoHeight) };
        panel.Children.Add(new TextBlock { Text = "VideoDrawing", Margin = new Thickness(0, 8, 0, 4) });
        panel.Children.Add(new Image { Source = new DrawingImage(drawing), Height = 170 });
        player.MediaOpened += (_, _) => Console.WriteLine("[Xsg] media drawing opened");
        player.MediaEnded += (_, _) => Console.WriteLine("[Xsg] media drawing ended");
        player.MediaFailed += (_, e) => Console.WriteLine("[Xsg] media drawing failed: " + e.ErrorException);
        player.Open(new Uri(path));
        player.Play();
        panel.Tag = player; // a player that nothing refers to may be collected
    }

    // The action has no events: the log shows what it asks of the system's player.
    private static void PlayAction(Panel panel, string path)
    {
        if (!PortableWpfServiceRegistry.TryGetAudioPlayback(out IPortableAudioPlaybackService service)) return;
        PortableWpfServiceRegistry.RegisterAudioPlayback(new LoggingService(service));
        var trigger = new EventTrigger(UIElement.MouseEnterEvent);
        trigger.Actions.Add(new SoundPlayerAction { Source = new Uri(path) });
        panel.Triggers.Add(trigger);
        var delay = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; // it loads its sound in the background
        delay.Tick += (_, _) =>
        {
            delay.Stop();
            Console.WriteLine("[Xsg] media action invoked");
            panel.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
        };
        delay.Start();
    }

    private sealed class LoggingService(IPortableAudioPlaybackService service) : IPortableAudioPlaybackService
    {
        public IPortableAudioPlayback Open(string path) => new LoggingPlayback(service.Open(path));

        public IPortableAudioPlayback Open(ReadOnlySpan<byte> data)
        {
            Console.WriteLine($"[Xsg] media action loaded {data.Length} bytes");
            return new LoggingPlayback(service.Open(data));
        }
    }

    private sealed class LoggingPlayback(IPortableAudioPlayback playback) : IPortableAudioPlayback
    {
        public TimeSpan Duration => playback.Duration;

        public TimeSpan Position { get => playback.Position; set => playback.Position = value; }

        public bool IsPlaying => playback.IsPlaying;

        public double Volume { set => playback.Volume = value; }

        public double Balance { set => playback.Balance = value; }

        public double SpeedRatio { set => playback.SpeedRatio = value; }

        public void Play()
        {
            playback.Play();
            var check = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            check.Tick += (_, _) =>
            {
                check.Stop();
                Console.WriteLine(FormattableString.Invariant($"[Xsg] media action playing={playback.IsPlaying} position {playback.Position.TotalSeconds:0.00} s"));
            };
            check.Start();
        }

        public void Pause() => playback.Pause();

        public void Dispose() => playback.Dispose();
    }

    // 16-bit mono PCM, 440 Hz, two seconds, quiet.
    private static string WriteTone()
    {
        const int Rate = 22050, Count = Rate * 2;
        string path = Path.Combine(Path.GetTempPath(), "xsg-tone.wav");
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("RIFF"u8);
        writer.Write(36 + Count * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(Rate);
        writer.Write(Rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(Count * 2);
        for (int i = 0; i < Count; i++)
            writer.Write((short)(3000 * Math.Sin(2 * Math.PI * 440 * i / Rate)));
        return path;
    }
}
