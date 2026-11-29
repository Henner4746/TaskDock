using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TaskDock.Native;

namespace TaskDock.Desktop;

public partial class DeskMonitor : UserControl
{
    private const int Samples = 60;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Queue<double> _cpu = new(), _ram = new(), _gpu = new();
    private long _prevIdle, _prevTotal;

    public DeskMonitor()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Sample();
        Loaded += (_, _) => { Sample(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    private void Sample()
    {
        double cpu = 0, ram = 0;
        if (Win32.GetSystemTimes(out long idle, out long kernel, out long user))
        {
            long total = kernel + user;
            long dIdle = idle - _prevIdle, dTotal = total - _prevTotal;
            bool first = _prevTotal == 0;
            _prevIdle = idle;
            _prevTotal = total;
            cpu = first || dTotal <= 0 ? 0 : Math.Clamp(1.0 - (double)dIdle / dTotal, 0, 1);
            if (first) return; // erster Wert ist der Durchschnitt seit dem Start – überspringen
        }
        var mem = new Win32.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Win32.MEMORYSTATUSEX>() };
        if (Win32.GlobalMemoryStatusEx(ref mem))
        {
            ram = mem.dwMemoryLoad / 100.0;
            double totalGb = mem.ullTotalPhys / 1024.0 / 1024 / 1024;
            double usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / 1024.0 / 1024 / 1024;
            RamDetail.Text = $"RAM · {usedGb:0.0}/{totalGb:0} GB"; // kurz, passt auch in Monospace-Schrift
        }

        CpuText.Text = $"{cpu * 100:0}%";
        RamText.Text = $"{ram * 100:0}%";
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        UptimeText.Text = up.TotalDays >= 1 ? $"läuft seit {(int)up.TotalDays} T {up.Hours} h" : $"läuft seit {up.Hours} h {up.Minutes} min";

        var gpu = Services.GpuMonitor.Read();
        GpuPanel.Visibility = gpu != null ? Visibility.Visible : Visibility.Collapsed;
        GpuColumn.Width = gpu != null ? new GridLength(1.2, GridUnitType.Star) : new GridLength(0);
        GpuLine.Visibility = GpuPanel.Visibility;
        if (gpu != null)
        {
            GpuText.Text = $"{gpu.Load * 100:0}%";
            GpuDetail.Text = gpu.TempC is double t ? $"GPU · {t:0} °C" : "GPU";
            Push(_gpu, gpu.Load);
        }

        Push(_cpu, cpu);
        Push(_ram, ram);
        Draw(_cpu, CpuLine, CpuArea);
        Draw(_ram, RamLine, RamArea);
        if (gpu != null) Draw(_gpu, GpuLine, null);
    }

    private static void Push(Queue<double> q, double v)
    {
        q.Enqueue(v);
        while (q.Count > Samples) q.Dequeue();
    }

    private void Draw(Queue<double> values, System.Windows.Shapes.Polyline line, System.Windows.Shapes.Path? area)
    {
        double w = Graph.ActualWidth, h = Graph.ActualHeight;
        if (w <= 0 || h <= 0 || values.Count < 2) return;
        double step = w / (Samples - 1);
        double x0 = w - (values.Count - 1) * step;
        var points = new PointCollection();
        int i = 0;
        foreach (var v in values)
            points.Add(new Point(x0 + i++ * step, h - 2 - v * (h - 4)));
        line.Points = points;
        if (area == null) return;

        var figure = new PathFigure { StartPoint = new Point(points[0].X, h), IsClosed = true };
        foreach (var p in points) figure.Segments.Add(new LineSegment(p, false));
        figure.Segments.Add(new LineSegment(new Point(points[^1].X, h), false));
        var geometry = new PathGeometry(new[] { figure });
        geometry.Freeze();
        area.Data = geometry;
    }
}
