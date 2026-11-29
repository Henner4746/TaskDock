using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TaskDock.Native;
using TaskDock.Services;

namespace TaskDock;

/// <summary>
/// Live-Vorschau der Fenster einer App beim Drüberfahren (wie bei der Windows-Taskleiste).
/// Die Bilder kommen als DWM-Miniaturen direkt vom Fenster – sie laufen live mit (Videos, Spiele, …).
/// Das Fenster ist bewusst nicht durchsichtig: auf "layered" Fenstern zeigt DWM keine Miniaturen.
/// </summary>
internal sealed class PreviewWindow : Window
{
    private const double MaxThumbH = 132, MaxThumbW = 236, MinThumbW = 120;

    private readonly StackPanel _tiles = new() { Orientation = Orientation.Horizontal };
    private readonly List<(IntPtr Thumb, FrameworkElement Slot, RECT Source)> _thumbs = new();
    private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private IntPtr _hwnd;
    private string _signature = "";

    public string? AppKey { get; private set; }

    public PreviewWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        SetResourceReference(BackgroundProperty, "MenuBg"); // folgt dem Dock-Stil (z. B. Hell)
        SetResourceReference(ForegroundProperty, "TextPrimary");
        FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
        UseLayoutRounding = true;
        Title = "TaskDock-Vorschau";
        Content = new Border { Padding = new Thickness(6), Child = _tiles };
        Left = -20000;
        Top = -20000;

        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); HidePreview(); };
        MouseEnter += (_, _) => _hideTimer.Stop();
        MouseLeave += (_, _) => ScheduleHide();

        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        long ex = Win32.GetExStyle(_hwnd) | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE;
        Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, new IntPtr(ex));
        int on = 1, round = 2, border = 0x00463F3A; // COLORREF (BGR) – dezenter grauer Rand
        Win32.DwmSetWindowAttribute(_hwnd, Win32.DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
        Win32.DwmSetWindowAttribute(_hwnd, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, ref round, sizeof(int));
        Win32.DwmSetWindowAttribute(_hwnd, 34 /*DWMWA_BORDER_COLOR*/, ref border, sizeof(int));
    }

    public bool IsShowing => IsVisible && AppKey != null;
    public IntPtr Handle => _hwnd;

    public void ScheduleHide()
    {
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    public void CancelHide() => _hideTimer.Stop();

    /// <summary>Zeigt die Fenster der App über (bzw. unter) dem Symbol an. anchor = Symbol in Bildschirm-Pixeln.</summary>
    public void ShowFor(AppItem app, Rect anchor, bool dockAtTop)
    {
        _hideTimer.Stop();
        var windows = app.Windows.Take(8).ToList();
        if (windows.Count == 0) { HidePreview(); return; }

        var sig = app.Key + "|" + string.Join("|", windows.Select(w => w.Hwnd + ":" + w.Title + ":" + Win32.IsIconic(w.Hwnd)));
        if (sig != _signature || !IsVisible) Build(app, windows);
        _signature = sig;
        AppKey = app.Key;

        if (!IsVisible) Show();
        UpdateLayout();

        // Position: mittig über dem Symbol, innerhalb des Bildschirms
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)Math.Ceiling(ActualWidth * dpi), h = (int)Math.Ceiling(ActualHeight * dpi);
        // Bildschirm des Symbols (Haupt-Dock oder Dock auf einem weiteren Bildschirm)
        var center = new Win32.POINT { X = (int)(anchor.X + anchor.Width / 2), Y = (int)(anchor.Y + anchor.Height / 2) };
        var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
        Win32.GetMonitorInfo(Win32.MonitorFromPoint(center, Win32.MONITOR_DEFAULTTONEAREST), ref mi);
        var monitor = mi.rcMonitor;
        int x = (int)(anchor.X + anchor.Width / 2 - w / 2.0);
        x = Math.Clamp(x, monitor.Left + 8, Math.Max(monitor.Left + 8, monitor.Right - w - 8));
        int gap = (int)(10 * dpi);
        int y = dockAtTop ? (int)anchor.Bottom + gap : (int)anchor.Top - h - gap;
        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, x, y, w, h, Win32.SWP_NOACTIVATE | 0x0040 /*SHOWWINDOW*/);
        UpdateLayout();
        PlaceThumbnails();
    }

    /// <summary>Nach einer Änderung der Fensterliste: Vorschau anpassen oder schließen.</summary>
    public void Refresh(AppItem? app, Func<AppItem, Rect?> anchorOf, bool dockAtTop)
    {
        if (!IsShowing) return;
        if (app == null || app.Windows.Count == 0) { HidePreview(); return; }
        if (anchorOf(app) is Rect anchor) ShowFor(app, anchor, dockAtTop);
    }

    public void HidePreview()
    {
        _hideTimer.Stop();
        ClearThumbnails();
        _tiles.Children.Clear();
        _signature = "";
        AppKey = null;
        if (IsVisible) Hide();
    }

    // ------------------------------------------------------------------ Aufbau

    private void Build(AppItem app, List<WindowInfo> windows)
    {
        ClearThumbnails();
        _tiles.Children.Clear();
        foreach (var info in windows)
        {
            var hwnd = info.Hwnd;
            bool minimized = Win32.IsIconic(hwnd);
            IntPtr thumb = IntPtr.Zero;
            RECT source = default;
            double tw = 180, th = 112;

            if (!minimized && DwmRegisterThumbnail(_hwnd, hwnd, out thumb) == 0)
            {
                source = VisibleFrame(hwnd);
                if (source.Width > 0 && source.Height > 0)
                {
                    double aspect = (double)source.Width / source.Height;
                    th = MaxThumbH;
                    tw = th * aspect;
                    if (tw > MaxThumbW) { tw = MaxThumbW; th = tw / aspect; }
                    if (tw < MinThumbW) tw = MinThumbW;
                }
            }
            else thumb = IntPtr.Zero;

            var slot = new Border
            {
                Width = tw,
                Height = th,
                CornerRadius = new CornerRadius(4),
                Background = Brushes.Transparent,
            };
            if (minimized || thumb == IntPtr.Zero) slot.SetResourceReference(Border.BackgroundProperty, "SoftHover");
            if (minimized || thumb == IntPtr.Zero)
            {
                var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                if (app.Icon != null) stack.Children.Add(new Image { Source = app.Icon, Width = 36, Height = 36 });
                stack.Children.Add(new TextBlock
                {
                    Text = minimized ? "Minimiert" : "Keine Vorschau",
                    FontSize = 11.5,
                    Margin = new Thickness(0, 6, 0, 0),
                    Foreground = (Brush)Application.Current.FindResource("TextSecondary"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
                slot.Child = stack;
            }

            var title = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(info.Title) ? app.Name : info.Title,
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 4, 0),
            };
            var close = new Button
            {
                Style = (Style)Application.Current.FindResource("MiniButton"),
                Width = 24,
                Height = 24,
                ToolTip = "Fenster schließen",
                Content = new TextBlock { Text = "", FontSize = 10, Style = (Style)Application.Current.FindResource("Glyph") },
                Opacity = 0,
            };
            close.Click += (_, e) =>
            {
                e.Handled = true;
                AppLauncher.Close(hwnd);
            };

            var header = new DockPanel { Height = 26, Margin = new Thickness(0, 0, 0, 6), LastChildFill = true };
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            if (app.Icon != null)
            {
                var icon = new Image { Source = app.Icon, Width = 16, Height = 16, Margin = new Thickness(2, 0, 0, 0) };
                RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
                DockPanel.SetDock(icon, Dock.Left);
                header.Children.Add(icon);
            }
            header.Children.Add(title);

            var content = new StackPanel { Width = tw };
            content.Children.Add(header);
            content.Children.Add(slot);

            var tile = new Border
            {
                Padding = new Thickness(8),
                Margin = new Thickness(2),
                CornerRadius = new CornerRadius(8),
                Background = Brushes.Transparent,
                Child = content,
                Cursor = Cursors.Hand,
                ToolTip = info.Title,
            };
            var hover = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
            bool active = hwnd == Win32.GetForegroundWindow();
            if (active) tile.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x60, 0xCD, 0xFF));
            tile.BorderThickness = new Thickness(active ? 1 : 0);
            tile.MouseEnter += (_, _) => { tile.Background = hover; close.Opacity = 1; };
            tile.MouseLeave += (_, _) => { tile.Background = Brushes.Transparent; close.Opacity = 0; };
            tile.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                HidePreview();
                AppLauncher.Activate(hwnd);
            };
            tile.MouseUp += (_, e) =>
            {
                if (e.ChangedButton != MouseButton.Middle) return;
                e.Handled = true;
                AppLauncher.Close(hwnd); // Mittelklick schließt – wie bei Windows
            };

            _tiles.Children.Add(tile);
            if (thumb != IntPtr.Zero) _thumbs.Add((thumb, slot, source));
        }
    }

    private void PlaceThumbnails()
    {
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        foreach (var (thumb, slot, source) in _thumbs)
        {
            if (!slot.IsLoaded && slot.ActualWidth == 0) continue;
            var r = slot.TransformToAncestor(this).TransformBounds(new Rect(slot.RenderSize));
            var props = new DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = DWM_TNP_RECTDESTINATION | DWM_TNP_RECTSOURCE | DWM_TNP_VISIBLE | DWM_TNP_OPACITY,
                rcDestination = new RECT
                {
                    Left = (int)Math.Round(r.Left * dpi),
                    Top = (int)Math.Round(r.Top * dpi),
                    Right = (int)Math.Round(r.Right * dpi),
                    Bottom = (int)Math.Round(r.Bottom * dpi),
                },
                rcSource = source,
                opacity = 255,
                fVisible = 1,
            };
            if (source.Width <= 0) props.dwFlags &= ~DWM_TNP_RECTSOURCE;
            DwmUpdateThumbnailProperties(thumb, ref props);
        }
    }

    private void ClearThumbnails()
    {
        foreach (var (thumb, _, _) in _thumbs) DwmUnregisterThumbnail(thumb);
        _thumbs.Clear();
    }

    /// <summary>Sichtbarer Fensterbereich (ohne unsichtbare Ränder/Schatten), relativ zum Fensterrechteck.</summary>
    private static RECT VisibleFrame(IntPtr hwnd)
    {
        if (!Win32.GetWindowRect(hwnd, out var wr)) return default;
        if (DwmGetWindowAttribute(hwnd, 9 /*DWMWA_EXTENDED_FRAME_BOUNDS*/, out RECT fr, Marshal.SizeOf<RECT>()) != 0)
            return new RECT { Left = 0, Top = 0, Right = wr.Width, Bottom = wr.Height };
        var r = new RECT
        {
            Left = Math.Max(0, fr.Left - wr.Left),
            Top = Math.Max(0, fr.Top - wr.Top),
            Right = Math.Min(wr.Width, fr.Right - wr.Left),
            Bottom = Math.Min(wr.Height, fr.Bottom - wr.Top),
        };
        // Maximierte Fenster ragen über den Bildschirm hinaus – nur den Teil auf dem Monitor zeigen
        var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
        if (Win32.IsZoomed(hwnd) && Win32.GetMonitorInfo(Win32.MonitorFromWindow(hwnd, Win32.MONITOR_DEFAULTTONEAREST), ref mi))
        {
            r.Left = Math.Max(r.Left, mi.rcWork.Left - wr.Left);
            r.Top = Math.Max(r.Top, mi.rcWork.Top - wr.Top);
            r.Right = Math.Min(r.Right, mi.rcWork.Right - wr.Left);
            r.Bottom = Math.Min(r.Bottom, mi.rcWork.Bottom - wr.Top);
        }
        return r;
    }

    protected override void OnClosed(EventArgs e)
    {
        ClearThumbnails();
        base.OnClosed(e);
    }

    // ------------------------------------------------------------------ DWM

    private const int DWM_TNP_RECTDESTINATION = 0x1, DWM_TNP_RECTSOURCE = 0x2, DWM_TNP_OPACITY = 0x4, DWM_TNP_VISIBLE = 0x8;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_THUMBNAIL_PROPERTIES
    {
        public int dwFlags;
        public RECT rcDestination;
        public RECT rcSource;
        public byte opacity;
        public int fVisible;
        public int fSourceClientAreaOnly;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);
}
