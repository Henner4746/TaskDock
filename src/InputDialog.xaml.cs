using System.Windows;
using System.Windows.Interop;
using TaskDock.Native;

namespace TaskDock;

public partial class InputDialog : Window
{
    private InputDialog(string title, string prompt, string? initial)
    {
        InitializeComponent();
        Title = title;
        PromptText.Text = prompt;
        Input.Text = initial ?? "";
        SourceInitialized += (_, _) =>
        {
            int on = 1; // dunkle Titelleiste
            Win32.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, Win32.DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
        };
        Loaded += (_, _) =>
        {
            Activate();
            Input.Focus();
            Input.SelectAll();
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    public static string? Ask(string title, string prompt, string? initial)
    {
        var dialog = new InputDialog(title, prompt, initial);
        return dialog.ShowDialog() == true ? dialog.Input.Text : null;
    }
}
