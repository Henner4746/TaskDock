using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TaskDock.Native;
using TaskDock.Services;

namespace TaskDock.Widgets;

/// <summary>Zeigt, was Claude Code gerade tut (liest nur den lokalen Sitzungsverlauf).</summary>
public partial class ClaudeWidget : UserControl
{
    private static readonly Brush Working = Frozen(0xD9, 0x77, 0x57);
    private static readonly Brush Waiting = Frozen(0x60, 0xCD, 0xFF);
    private static readonly Brush Done = Frozen(0x3D, 0xDC, 0x84);
    private static readonly Brush Idle = Frozen(0x8A, 0x8D, 0x96);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly TextBlock _tipText = new();
    private List<FileInfo> _sessions = new();
    private ClaudeStatus? _status;
    private string? _file;
    private long _fileLength;
    private DateTime _fileTime;
    private int _ticks;
    private bool _pulsing, _iconTried;
    private string? _claudeAumid;
    private Settings? _settings;

    public ClaudeWidget()
    {
        InitializeComponent();
        Root.ToolTip = new ToolTip { Content = _tipText, Placement = PlacementMode.Top };
        _timer.Tick += (_, _) => Tick();
    }

    public void Init(Settings settings)
    {
        _settings = settings;
        Tick();
        _timer.Start();
    }

    private double _iconScale = 1;

    /// <summary>Dock-Größe: Icon in passender Auflösung neu laden.</summary>
    public double IconScale
    {
        get => _iconScale;
        set
        {
            if (Math.Abs(value - _iconScale) < 0.01) return;
            _iconScale = value;
            _iconTried = false;
        }
    }

    internal string DebugText => $"{HeadText.Text} | {ActivityText.Text} | {_tipText.Text.Replace("\n", " | ")}";

    private void Tick()
    {
        try
        {
            if (_ticks++ % 5 == 0 || _file == null) _sessions = ClaudeActivity.FindRecentSessions();
            var newest = _sessions.FirstOrDefault();
            newest?.Refresh();
            if (newest == null || !newest.Exists || DateTime.Now - newest.LastWriteTime > ClaudeActivity.ActiveWindow)
            {
                _status = null;
                _file = null;
                Render();
                return;
            }
            if (newest.FullName != _file || newest.Length != _fileLength || newest.LastWriteTime != _fileTime)
            {
                _file = newest.FullName;
                _fileLength = newest.Length;
                _fileTime = newest.LastWriteTime;
                _status = ClaudeActivity.Parse(_file);
                if (_status != null)
                    _status.OtherActiveSessions = _sessions.Count(f => f.FullName != _file && DateTime.Now - f.LastWriteTime < TimeSpan.FromMinutes(5));
            }
            Render();
        }
        catch (Exception ex) { Log.Error("Claude-Widget", ex); }
    }

    private void Render()
    {
        var s = _status;
        if (s == null || s.State == ClaudeState.None)
        {
            Root.Visibility = Visibility.Collapsed;
            SetPulse(false);
            return;
        }
        Root.Visibility = Visibility.Visible;
        EnsureIcon();

        var now = DateTimeOffset.Now;
        var sinceLast = now - s.LastEvent;
        string head;
        Brush dot;
        bool pulse = false;
        string activity = s.Activity;

        switch (s.State)
        {
            case ClaudeState.Working when sinceLast > TimeSpan.FromMinutes(15):
                head = "Claude · keine Aktivität";
                dot = Idle;
                break;
            case ClaudeState.Working:
                head = "Claude arbeitet" + (s.TurnStart is { } t && now > t ? " · " + Format(now - t) : "");
                if (sinceLast > TimeSpan.FromSeconds(15)) activity += " · " + Format(sinceLast);
                dot = Working;
                pulse = true;
                break;
            case ClaudeState.Waiting:
                head = "Claude wartet auf dich";
                dot = Waiting;
                pulse = true;
                break;
            case ClaudeState.Done:
                head = "Claude ist fertig";
                dot = Done;
                if (activity.StartsWith("Wartet", StringComparison.Ordinal) && s.Title != null) activity = s.Title;
                break;
            default:
                head = "Claude gestoppt";
                dot = Idle;
                break;
        }

        HeadText.Text = head;
        ActivityText.Text = activity;
        Dot.Fill = dot;
        SetPulse(pulse);

        var tip = new List<string>();
        tip.Add(s.Title != null ? $"Sitzung: {s.Title}" : "Claude Code");
        if (!string.IsNullOrEmpty(s.Project)) tip.Add($"Ordner: {s.Project}");
        if (s.PlanStep != null) tip.Add(s.PlanStep);
        tip.Add($"Zuletzt: {s.Activity} ({s.LastEvent.ToLocalTime():t})");
        if (s.OtherActiveSessions > 0)
            tip.Add(s.OtherActiveSessions == 1 ? "+1 weitere aktive Sitzung" : $"+{s.OtherActiveSessions} weitere aktive Sitzungen");
        tip.Add("Klicken: Claude öffnen");
        _tipText.Text = string.Join("\n", tip);
    }

    private void SetPulse(bool on)
    {
        if (on == _pulsing) return;
        _pulsing = on;
        if (on)
        {
            var anim = new DoubleAnimation(1, 0.3, TimeSpan.FromMilliseconds(850))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            Timeline.SetDesiredFrameRate(anim, 12); // sparsam: das Dock ist ein transparentes Fenster
            Dot.BeginAnimation(OpacityProperty, anim);
        }
        else
        {
            Dot.BeginAnimation(OpacityProperty, null);
            Dot.Opacity = 1;
        }
    }

    /// <summary>Icon der installierten Claude-App, sonst ein oranges Ersatz-Symbol.</summary>
    private void EnsureIcon()
    {
        if (_iconTried) return;
        _iconTried = true;
        _claudeAumid = _settings?.Pins.FirstOrDefault(p => p.Aumid?.StartsWith("Claude_", StringComparison.OrdinalIgnoreCase) == true)?.Aumid
                       ?? WindowEnumerator.GetTaskbarWindows().FirstOrDefault(IsClaudeWindow)?.Aumid;
        if (_claudeAumid == null) return;
        int px = (int)Math.Round(28 * VisualTreeHelper.GetDpi(this).DpiScaleX * _iconScale);
        var icon = ShellInterop.GetShellIcon(@"shell:AppsFolder\" + _claudeAumid, px);
        if (icon != null)
        {
            IconImage.Source = icon;
            IconFallback.Visibility = Visibility.Collapsed;
        }
    }

    private static bool IsClaudeWindow(WindowInfo w) =>
        w.ExePath != null && Path.GetFileName(w.ExePath).Equals("claude.exe", StringComparison.OrdinalIgnoreCase);

    private void OnClick(object sender, RoutedEventArgs e)
    {
        var window = WindowEnumerator.GetTaskbarWindows().FirstOrDefault(IsClaudeWindow);
        if (window != null) AppLauncher.Activate(window.Hwnd);
        else if (_claudeAumid != null) AppLauncher.Launch(null, null, _claudeAumid);
    }

    private static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
