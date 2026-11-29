using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TaskDock.Native;

namespace TaskDock.Widgets;

public partial class ClockWidget : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _showSeconds;
    private int _ticks;

    public ClockWidget()
    {
        InitializeComponent();
        _showSeconds = ReadShowSeconds();
        _timer.Tick += (_, _) =>
        {
            if (++_ticks % 30 == 0) _showSeconds = ReadShowSeconds();
            Update();
        };
        Update();
        _timer.Start();
    }

    /// <summary>Übernimmt die Windows-Einstellung "Sekunden in der Uhr anzeigen".</summary>
    private static bool ReadShowSeconds()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            return key?.GetValue("ShowSecondsInSystemClock") is int v && v != 0;
        }
        catch { return false; }
    }

    private void Update()
    {
        var now = DateTime.Now;
        var culture = CultureInfo.CurrentCulture;
        TimeText.Text = now.ToString(_showSeconds ? "T" : "t", culture);
        DateText.Text = culture.TwoLetterISOLanguageName == "de"
            ? now.ToString("ddd, d. MMM", culture)
            : now.ToString("ddd, MMM d", culture);
        ToolTip = now.ToString("D", culture) + "\nKlicken: Kalender & Benachrichtigungen";
    }

    // Win+N öffnet Benachrichtigungen und Kalender
    private void OnClick(object sender, RoutedEventArgs e) => Win32.SendKeys(Win32.VK_LWIN, (byte)'N');
}
