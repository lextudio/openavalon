using System.Runtime.InteropServices;
using System.Windows;

namespace WpfXsgHello;

public partial class MainWindow : Window
{
    private int _clicks;

    public MainWindow()
    {
        InitializeComponent();
        Info.Text = $"{RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})";
        // A smoke run can ask the window to close itself once it has rendered.
        if (Environment.GetEnvironmentVariable("WPFXSGHELLO_EXIT_AFTER_MS") is { } delay && int.TryParse(delay, out int ms))
        {
            ContentRendered += async (_, _) =>
            {
                Console.WriteLine($"WPFXSGHELLO rendered {ActualWidth}x{ActualHeight}");
                await Task.Delay(ms);
                Close();
            };
        }
    }

    private void OnClick(object sender, RoutedEventArgs e)
        => Counter.Text = $"Clicked {++_clicks} time(s)";
}
