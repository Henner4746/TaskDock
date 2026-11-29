using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using TaskDock.Native;

namespace TaskDock.Widgets;

/// <summary>
/// Infobereich im Dock: Symbole von Hintergrund-Programmen (Discord, Steam, OneDrive …).
/// Linksklick, Doppelklick und Rechtsklick (Menü des Programms) werden an das Programm weitergegeben.
/// Bei vielen Symbolen landen die übrigen hinter dem Pfeil.
/// </summary>
public sealed class TrayWidget : UserControl
{
    private int _maxInline = 6;
    private readonly StackPanel _inline = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _more;
    private readonly Popup _flyout;
    private readonly WrapPanel _flyoutPanel = new() { MaxWidth = 6 * 34 };
    private TrayHost? _host;
    private bool _enabled = true;

    public TrayWidget()
    {
        _more = new Button
        {
            Style = (Style)Application.Current.FindResource("MiniButton"),
            ToolTip = "Weitere Symbole",
            Content = new TextBlock { Text = "", Style = (Style)Application.Current.FindResource("Glyph"), FontSize = 11 },
            Visibility = Visibility.Collapsed,
        };
        _flyout = new Popup
        {
            PlacementTarget = _more,
            Placement = PlacementMode.Top,
            VerticalOffset = -10,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
        };
        var flyoutBorder = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 0, 8),
            Child = _flyoutPanel,
        };
        flyoutBorder.SetResourceReference(Border.BackgroundProperty, "MenuBg");
        flyoutBorder.SetResourceReference(Border.BorderBrushProperty, "MenuBorder");
        _flyout.Child = flyoutBorder;
        _more.Click += (_, _) => _flyout.IsOpen = !_flyout.IsOpen;

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_inline);
        row.Children.Add(_more);
        var card = new Border { Style = (Style)Application.Current.FindResource("Card"), Padding = new Thickness(4, 0, 4, 0), Child = row };
        var root = new Grid();
        root.Children.Add(card);
        root.Children.Add(_flyout);
        Content = root;
        Visibility = Visibility.Collapsed;
    }

    /// <summary>Wie viele Symbole direkt im Dock stehen (der Rest hinter dem Pfeil) – weniger, wenn es eng wird.</summary>
    public int MaxInline
    {
        get => _maxInline;
        set
        {
            if (_maxInline == value) return;
            _maxInline = value;
            Rebuild();
        }
    }

    public int Count => _host?.Icons.Count ?? 0;

    internal void Attach(TrayHost? host)
    {
        if (_host != null) _host.Changed -= Rebuild;
        _host = host;
        if (_host != null) _host.Changed += Rebuild;
        Rebuild();
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            Rebuild();
        }
    }

    private void Rebuild()
    {
        _inline.Children.Clear();
        _flyoutPanel.Children.Clear();
        var icons = _enabled && _host != null ? _host.Icons : Array.Empty<TrayIcon>();
        Visibility = icons.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (icon, i) in icons.Select((x, i) => (x, i)))
        {
            var b = IconButton(icon);
            if (i < _maxInline) _inline.Children.Add(b);
            else _flyoutPanel.Children.Add(b);
        }
        _more.Visibility = icons.Count > MaxInline ? Visibility.Visible : Visibility.Collapsed;
        if (icons.Count <= MaxInline) _flyout.IsOpen = false;
    }

    private Button IconButton(TrayIcon icon)
    {
        var img = new Image { Source = icon.Icon, Width = 18, Height = 18 };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var b = new Button
        {
            Style = (Style)Application.Current.FindResource("MiniButton"),
            Content = img,
            ToolTip = string.IsNullOrWhiteSpace(icon.Tip) ? null : icon.Tip,
            Margin = new Thickness(1, 0, 1, 0),
        };
        ToolTipService.SetPlacement(b, PlacementMode.Top);
        b.PreviewMouseUp += (_, e) =>
        {
            if (_host == null) return;
            var p = Center(b);
            if (e.ChangedButton == MouseButton.Left) _host.LeftClick(icon, p);
            else if (e.ChangedButton == MouseButton.Right) _host.RightClick(icon, p);
            else return;
            e.Handled = true;
        };
        b.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left || _host == null) return;
            _host.DoubleClick(icon, Center(b));
            e.Handled = true;
        };
        b.MouseEnter += (_, _) => _host?.Hover(icon, Center(b));
        return b;
    }

    /// <summary>Mitte des Symbols in Bildschirm-Pixeln (dort öffnen Programme ihr Menü).</summary>
    private static Point Center(FrameworkElement el) =>
        PresentationSource.FromVisual(el) != null ? el.PointToScreen(new Point(el.ActualWidth / 2, el.ActualHeight / 2)) : new Point();
}
