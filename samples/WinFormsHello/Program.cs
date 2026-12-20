using System.Runtime.InteropServices;

namespace WinFormsHello;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

internal sealed class MainForm : Form
{
    private int _clicks;

    public MainForm()
    {
        Text = "Hello from OpenAvalon Windows Forms";
        ClientSize = new Size(480, 240);
        var info = new Label { Text = $"{RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})", AutoSize = true, Location = new Point(16, 16) };
        var counter = new Label { Text = "Not clicked yet", AutoSize = true, Location = new Point(16, 96) };
        var button = new Button { Text = "Click me", Location = new Point(16, 56), AutoSize = true };
        button.Click += (_, _) => counter.Text = $"Clicked {++_clicks} time(s)";
        Controls.AddRange([info, button, counter]);

        // A smoke run can ask the form to close itself once it is shown, and to save what it draws.
        if (Environment.GetEnvironmentVariable("WINFORMSHELLO_EXIT_AFTER_MS") is { } delay && int.TryParse(delay, out int ms))
        {
            Shown += async (_, _) =>
            {
                Console.WriteLine($"WINFORMSHELLO shown {ClientSize.Width}x{ClientSize.Height}");
                if (Environment.GetEnvironmentVariable("WINFORMSHELLO_SNAPSHOT") is { Length: > 0 } snapshot)
                {
                    using var bitmap = new Bitmap(Width, Height);
                    DrawToBitmap(bitmap, new Rectangle(0, 0, Width, Height));
                    bitmap.Save(snapshot, System.Drawing.Imaging.ImageFormat.Png);
                    Console.WriteLine($"WINFORMSHELLO snapshot {snapshot}");
                }
                await Task.Delay(ms);
                Close();
            };
        }
    }
}
