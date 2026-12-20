using System.Windows;
using Forms = System.Windows.Forms;

namespace WpfWinFormsHello;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Host.Child = new Forms.Label { Text = "A Windows Forms label in a WindowsFormsHost", AutoSize = true };
        // A smoke run opens the Forms window itself, then closes both.
        if (Environment.GetEnvironmentVariable("WPFWINFORMSHELLO_EXIT_AFTER_MS") is { } delay && int.TryParse(delay, out int ms))
        {
            ContentRendered += async (_, _) =>
            {
                Console.WriteLine($"WPFWINFORMSHELLO rendered {ActualWidth}x{ActualHeight}");
                Forms.Form form = CreateForm();
                form.Shown += (_, _) => Console.WriteLine($"WPFWINFORMSHELLO form shown {form.ClientSize.Width}x{form.ClientSize.Height}");
                form.Show();
                Console.WriteLine($"WPFWINFORMSHELLO form visible={form.Visible} handle={form.IsHandleCreated} host={Host.Child?.IsHandleCreated}");
                await Task.Delay(ms);
                form.Close();
                Close();
            };
        }
    }

    private static Forms.Form CreateForm()
    {
        var form = new Forms.Form { Text = "A Windows Forms window", ClientSize = new System.Drawing.Size(320, 120) };
        form.Controls.Add(new Forms.Label { Text = "Opened from WPF", AutoSize = true, Location = new System.Drawing.Point(16, 16) });
        return form;
    }

    private void OnOpenForm(object sender, RoutedEventArgs e) => CreateForm().Show();
}
