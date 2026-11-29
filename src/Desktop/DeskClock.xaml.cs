using System.Globalization;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TaskDock.Desktop;

public partial class DeskClock : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    public DeskClock()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Update();
        Update();
        _timer.Start();
    }

    private void Update()
    {
        var now = DateTime.Now;
        var culture = CultureInfo.CurrentCulture;
        string time = now.ToString("t", culture), suffix = "";
        foreach (var designator in new[] { culture.DateTimeFormat.AMDesignator, culture.DateTimeFormat.PMDesignator })
        {
            if (!string.IsNullOrEmpty(designator) && time.EndsWith(designator, StringComparison.Ordinal))
            {
                suffix = " " + designator;
                time = time[..^designator.Length].Trim();
            }
        }
        TimeMain.Text = time;
        TimeSuffix.Text = suffix;
        DateText.Text = now.ToString("D", culture);
        Greeting.Text = now.Hour switch
        {
            >= 5 and < 11 => "Guten Morgen",
            >= 11 and < 17 => "Guten Tag",
            >= 17 and < 22 => "Guten Abend",
            _ => "Gute Nacht",
        };
    }
}
