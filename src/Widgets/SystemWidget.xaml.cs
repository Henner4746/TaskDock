using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TaskDock.Native;

namespace TaskDock.Widgets;

/// <summary>Netzwerk und Akku. Klick öffnet die Schnelleinstellungen (Win+A). Lautstärke: siehe SoundWidget.</summary>
public partial class SystemWidget : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private string _netText = "", _batText = "";

    public SystemWidget()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Update();
        Update();
        _timer.Start();
    }

    private void Update()
    {
        UpdateNetwork();
        UpdateBattery();
        ToolTip = string.Join("\n", new[] { _netText, _batText }.Where(s => s.Length > 0))
                  + "\nKlick: Schnelleinstellungen (WLAN, Bluetooth, Ton …)";
    }

    private void UpdateNetwork()
    {
        bool up = false, wifi = false;
        try
        {
            var active = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                            && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                            && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .ToList();
            up = active.Count > 0 && NetworkInterface.GetIsNetworkAvailable();
            wifi = active.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
        }
        catch { }
        NetGlyph.Text = wifi ? "" : "";
        NetGlyph.Opacity = up ? 1 : 0.35;
        _netText = !up ? "Netzwerk: nicht verbunden" : wifi ? "Netzwerk: WLAN verbunden" : "Netzwerk: Kabel verbunden";
    }

    private void UpdateBattery()
    {
        if (Win32.GetSystemPowerStatus(out var ps) && ps.BatteryFlag != 128 && ps.BatteryFlag != 255 && ps.BatteryLifePercent <= 100)
        {
            bool charging = ps.ACLineStatus == 1;
            BatteryPanel.Visibility = Visibility.Visible;
            BatText.Text = (charging ? "⚡" : "") + ps.BatteryLifePercent + "%";
            _batText = $"Akku: {ps.BatteryLifePercent} %{(charging ? " (lädt)" : "")}";
        }
        else
        {
            BatteryPanel.Visibility = Visibility.Collapsed;
            _batText = "";
        }
    }

    // Win+A öffnet die Schnelleinstellungen (WLAN, Ton, Bluetooth …)
    private void OnClick(object sender, RoutedEventArgs e) => Win32.SendKeys(Win32.VK_LWIN, (byte)'A');
}
