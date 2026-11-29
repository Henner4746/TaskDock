using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using TaskDock.Services;

namespace TaskDock.Desktop;

/// <summary>
/// Stile für die Desktop-Widgets. Jeder Stil ist ein ResourceDictionary mit denselben Schlüsseln
/// (DeskCard, DeskLabel, DeskText …); die Widgets greifen per DynamicResource darauf zu und
/// wechseln deshalb sofort, wenn ein anderer Stil eingesetzt wird.
/// </summary>
internal static class DeskThemes
{
    public static readonly (string Id, string Name)[] All =
    {
        ("glass", "Glas"),
        ("light", "Hell"),
        ("neon", "Neon"),
        ("minimal", "Minimal"),
        ("aurora", "Cover-Farben"),
        ("terminal", "Terminal"),
        ("pastel", "Pastell"),
        ("cyber", "Cyberpunk"),
    };

    private static readonly Dictionary<string, ResourceDictionary> Cache = new();

    public static ResourceDictionary Get(string? id)
    {
        id = All.Any(t => t.Id == id) ? id! : "glass";
        if (!Cache.TryGetValue(id, out var dict)) Cache[id] = dict = Build(Spec(id));
        return dict;
    }

    // ------------------------------------------------------------------ Bausteine

    private sealed class ThemeSpec
    {
        public Brush CardBg = B("#DE15161B"), CardBorder = B("#26FFFFFF");
        public Thickness BorderThickness = new(1);
        public CornerRadius Radius = new(22);
        public Effect? CardEffect = Shadow(Colors.Black, 26, 4, 0.5);

        public Brush Text = B("#F2FFFFFF"), Text2 = B("#A6FFFFFF"), Label = B("#A6FFFFFF");
        public Brush Accent = B("#60CDFF"), OnAccent = B("#101114"), Track = B("#26FFFFFF");
        public Brush Cpu = B("#3DDC84"), Ram = B("#60CDFF"), Gpu = B("#FFB98CFF");
        public Brush Hover = B("#24FFFFFF"), ButtonBg = B("#12FFFFFF");
        public Brush PlayBg = B("#FFFFFFFF"), PlayFg = B("#FF121212");

        public Brush ClockBg = B("#01000000"), ClockText = B("#FFFFFFFF");
        public Effect? ClockEffect = Shadow(Colors.Black, 22, 0, 0.65);
        public CornerRadius ClockRadius = new(0);
        public Thickness ClockPadding = new(0);

        public FontFamily Font = new("Segoe UI"), TimeFont = new("Segoe UI");
        public FontWeight TimeWeight = FontWeights.Light, LabelWeight = FontWeights.SemiBold;

        /// <summary>Milchglas: weichgezeichneter Live-Hintergrund scheint durch die Karte.</summary>
        public bool Blur, ClockBlur;
        public Thickness CardMargin = new(18), ClockMargin = new(16);
    }

    /// <summary>Gemeinsame Einstellungen für Glas-Stile: kein Schatten (er würde durch das Glas durchscheinen).</summary>
    private static ThemeSpec Glass(ThemeSpec s)
    {
        s.Blur = true;
        s.CardEffect = null;
        if (s.ClockBlur) s.ClockEffect = null;
        return s;
    }

    private static ResourceDictionary Build(ThemeSpec s)
    {
        var d = new ResourceDictionary
        {
            ["DeskText"] = s.Text,
            ["DeskTextSecondary"] = s.Text2,
            ["DeskAccent"] = s.Accent,
            ["DeskOnAccent"] = s.OnAccent,
            ["DeskTrack"] = s.Track,
            ["DeskCpu"] = s.Cpu,
            ["DeskRam"] = s.Ram,
            ["DeskCpuFill"] = Faded(s.Cpu, 0.18),
            ["DeskRamFill"] = Faded(s.Ram, 0.14),
            ["DeskGpu"] = s.Gpu,
            ["DeskHover"] = s.Hover,
            ["DeskButtonBg"] = s.ButtonBg,
            ["DeskPlayBg"] = s.PlayBg,
            ["DeskPlayFg"] = s.PlayFg,
            ["DeskClockText"] = s.ClockText,
            ["DeskFont"] = s.Font,
            ["DeskTimeFont"] = s.TimeFont,
            ["DeskTimeWeight"] = s.TimeWeight,
            ["DeskBlur"] = s.Blur,
            ["DeskClockBlur"] = s.ClockBlur,
        };

        // Hintergründe und Effekte als eigene Ressourcen (per DynamicResource im Stil): Werte direkt in einem
        // Stil friert WPF ein – dann könnte "Cover-Farben" sie nicht mehr umfärben.
        d["DeskCardBg"] = s.CardBg;
        d["DeskClockBg"] = s.ClockBg;
        if (s.CardEffect != null) d["DeskCardFx"] = s.CardEffect;
        if (s.ClockEffect != null) d["DeskClockFx"] = s.ClockEffect;

        var card = new Style(typeof(System.Windows.Controls.Border));
        card.Setters.Add(new Setter(System.Windows.Controls.Border.BackgroundProperty, new DynamicResourceExtension("DeskCardBg")));
        card.Setters.Add(new Setter(System.Windows.Controls.Border.BorderBrushProperty, s.CardBorder));
        card.Setters.Add(new Setter(System.Windows.Controls.Border.BorderThicknessProperty, s.BorderThickness));
        card.Setters.Add(new Setter(System.Windows.Controls.Border.CornerRadiusProperty, s.Radius));
        card.Setters.Add(new Setter(System.Windows.Controls.Border.PaddingProperty, new Thickness(18)));
        card.Setters.Add(new Setter(FrameworkElement.MarginProperty, s.CardMargin));
        if (s.CardEffect != null) card.Setters.Add(new Setter(UIElement.EffectProperty, new DynamicResourceExtension("DeskCardFx")));
        d["DeskCard"] = card;

        var clock = new Style(typeof(System.Windows.Controls.Border));
        clock.Setters.Add(new Setter(System.Windows.Controls.Border.BackgroundProperty, new DynamicResourceExtension("DeskClockBg")));
        clock.Setters.Add(new Setter(System.Windows.Controls.Border.CornerRadiusProperty, s.ClockRadius));
        clock.Setters.Add(new Setter(System.Windows.Controls.Border.PaddingProperty, s.ClockPadding));
        clock.Setters.Add(new Setter(FrameworkElement.MarginProperty, s.ClockMargin));
        if (s.ClockEffect != null) clock.Setters.Add(new Setter(UIElement.EffectProperty, new DynamicResourceExtension("DeskClockFx")));
        d["DeskClockCard"] = clock;

        var label = new Style(typeof(System.Windows.Controls.TextBlock));
        label.Setters.Add(new Setter(System.Windows.Controls.TextBlock.FontSizeProperty, 11.0));
        label.Setters.Add(new Setter(System.Windows.Controls.TextBlock.FontWeightProperty, s.LabelWeight));
        label.Setters.Add(new Setter(System.Windows.Controls.TextBlock.ForegroundProperty, s.Label));
        d["DeskLabel"] = label;
        return d;
    }

    private static ThemeSpec Spec(string id) => id switch
    {
        "glass" => Glass(new ThemeSpec
        {
            // durchsichtig: leichte dunkle Tönung über dem weichgezeichneten Hintergrund, heller Glasrand
            CardBg = Gradient("#6E1A1B22", "#52101116"), CardBorder = Gradient("#66FFFFFF", "#1AFFFFFF"),
            Text2 = B("#CCFFFFFF"), Label = B("#BFFFFFFF"), Track = B("#33FFFFFF"),
            Hover = B("#2EFFFFFF"), ButtonBg = B("#1FFFFFFF"),
        }),
        "light" => Glass(new ThemeSpec
        {
            // Milchglas: helle Tönung über dem weichgezeichneten Hintergrund
            CardBg = Gradient("#C8F8F9FC", "#A8EEF1F7"), CardBorder = Gradient("#CCFFFFFF", "#40FFFFFF"),
            ClockBlur = true,
            Text = B("#FF1B1D24"), Text2 = B("#FF4E5361"), Label = B("#FF5F6472"),
            Accent = B("#FF0067C0"), OnAccent = B("#FFFFFFFF"), Track = B("#26000000"),
            Cpu = B("#FF13A35B"), Ram = B("#FF0067C0"), Gpu = B("#FF8A3FFC"), Hover = B("#1A000000"), ButtonBg = B("#12000000"),
            PlayBg = B("#FF1B1D24"), PlayFg = B("#FFFFFFFF"),
            ClockBg = Gradient("#C8F8F9FC", "#A8EEF1F7"), ClockText = B("#FF1B1D24"), ClockRadius = new(24),
            ClockPadding = new(24, 14, 24, 16),
        }),
        "neon" => new ThemeSpec
        {
            CardBg = B("#EB07070D"), CardBorder = Gradient("#FFFF2BD6", "#FF00F0FF"), BorderThickness = new(1.5),
            Radius = new(18), CardEffect = Shadow(C("#FF2BD6"), 26, 0, 0.6),
            Text = B("#FFFFFFFF"), Text2 = B("#FFB9C3FF"), Label = B("#FF00F0FF"),
            Accent = B("#FF00F0FF"), OnAccent = B("#FF07070D"), Track = B("#2600F0FF"),
            Cpu = B("#FF39FF14"), Ram = B("#FFFF2BD6"), Gpu = B("#FF00F0FF"), Hover = B("#2600F0FF"), ButtonBg = B("#1600F0FF"),
            PlayBg = B("#FF00F0FF"), PlayFg = B("#FF07070D"),
            ClockText = B("#FFFFFFFF"), ClockEffect = Shadow(C("#00F0FF"), 28, 0, 0.95),
            Font = new("Bahnschrift"), TimeFont = new("Bahnschrift"), TimeWeight = FontWeights.Light,
        },
        "minimal" => new ThemeSpec
        {
            CardBg = B("#01000000"), CardBorder = B("#00000000"), BorderThickness = new(0), Radius = new(0),
            CardEffect = Shadow(Colors.Black, 14, 0, 0.7),
            Text = B("#FFFFFFFF"), Text2 = B("#CCFFFFFF"), Label = B("#99FFFFFF"),
            Accent = B("#FFFFFFFF"), OnAccent = B("#FF000000"), Track = B("#40FFFFFF"),
            Cpu = B("#FFFFFFFF"), Ram = B("#99FFFFFF"), Gpu = B("#66FFFFFF"), Hover = B("#1FFFFFFF"), ButtonBg = B("#1AFFFFFF"),
            Font = new("Segoe UI Light, Segoe UI"), TimeFont = new("Segoe UI"), TimeWeight = FontWeights.Thin,
            LabelWeight = FontWeights.Normal,
        },
        "aurora" => AuroraSpec(),
        "terminal" => new ThemeSpec
        {
            CardBg = B("#F2050A06"), CardBorder = B("#6633FF66"), Radius = new(6), CardEffect = Shadow(C("#33FF66"), 18, 0, 0.3),
            Text = B("#FF33FF66"), Text2 = B("#FF1FA34A"), Label = B("#FF33FF66"),
            Accent = B("#FF33FF66"), OnAccent = B("#FF050A06"), Track = B("#2233FF66"),
            Cpu = B("#FF33FF66"), Ram = B("#FFFFB000"), Gpu = B("#FF5FD7FF"), Hover = B("#2233FF66"), ButtonBg = B("#1433FF66"),
            PlayBg = B("#FF33FF66"), PlayFg = B("#FF050A06"),
            ClockBg = B("#F2050A06"), ClockText = B("#FF33FF66"), ClockRadius = new(6), ClockPadding = new(24, 14, 24, 16),
            ClockEffect = Shadow(C("#33FF66"), 22, 0, 0.35),
            Font = new("Cascadia Mono, Consolas"), TimeFont = new("Cascadia Mono, Consolas"), TimeWeight = FontWeights.Normal,
            LabelWeight = FontWeights.Normal,
        },
        "pastel" => Glass(new ThemeSpec
        {
            CardBg = Gradient("#C8FFE3EE", "#C8E3ECFF"), CardBorder = B("#99FFFFFF"), BorderThickness = new(1.5),
            Radius = new(30), ClockBlur = true,
            Text = B("#FF3B3355"), Text2 = B("#FF7A7393"), Label = B("#FFB06A8A"),
            Accent = B("#FFFF7AA8"), OnAccent = B("#FFFFFFFF"), Track = B("#1F3B3355"),
            Cpu = B("#FF4DB892"), Ram = B("#FF7B87F5"), Gpu = B("#FFFF7AA8"), Hover = B("#143B3355"), ButtonBg = B("#1A3B3355"),
            PlayBg = B("#FFFF7AA8"), PlayFg = B("#FFFFFFFF"),
            ClockBg = Gradient("#C8FFE3EE", "#C8E3ECFF"), ClockText = B("#FF3B3355"), ClockRadius = new(30),
            ClockPadding = new(26, 14, 26, 18),
            TimeWeight = FontWeights.SemiBold,
        }),
        "cyber" => new ThemeSpec
        {
            CardBg = B("#F00B0B10"), CardBorder = B("#FFFCEE0A"), BorderThickness = new(5, 0, 0, 0), Radius = new(0),
            CardEffect = new DropShadowEffect { Color = C("#FF003C"), BlurRadius = 0, ShadowDepth = 6, Direction = 315, Opacity = 0.9 },
            Text = B("#FFFFFFFF"), Text2 = B("#B3FFFFFF"), Label = B("#FFFCEE0A"),
            Accent = B("#FFFCEE0A"), OnAccent = B("#FF000000"), Track = B("#33FCEE0A"),
            Cpu = B("#FF00F0FF"), Ram = B("#FFFF003C"), Gpu = B("#FFFCEE0A"), Hover = B("#26FCEE0A"), ButtonBg = B("#1AFCEE0A"),
            PlayBg = B("#FFFCEE0A"), PlayFg = B("#FF000000"),
            ClockText = B("#FFFCEE0A"),
            ClockEffect = new DropShadowEffect { Color = C("#FF003C"), BlurRadius = 0, ShadowDepth = 5, Direction = 315, Opacity = 0.95 },
            Font = new("Bahnschrift SemiCondensed, Bahnschrift"), TimeFont = new("Bahnschrift SemiCondensed, Bahnschrift"),
            TimeWeight = FontWeights.Bold,
        },
        _ => new ThemeSpec(),
    };

    // ------------------------------------------------------------------ Cover-Farben (live)

    // Letzte Cover-Farben. Die Farb-Objekte werden bei jedem Song NEU angelegt und im Stil ausgetauscht:
    // WPF friert Ressourcen ein, sobald Fenster sie benutzen – Umfärben vorhandener Objekte warf dann einen
    // Fehler, und der hat die Songwechsel-Meldung für alle anderen Widgets abgebrochen.
    private static Color[] _auroraPalette =
    {
        Color.FromRgb(0x7A, 0x4C, 0xFF), Color.FromRgb(0x2A, 0x9C, 0xC8), Color.FromRgb(0xFF, 0x7A, 0xC8),
    };

    private static ThemeSpec AuroraSpec()
    {
        var (bg, accent, cpu, gpu, glow, clockGlow) = AuroraValues(_auroraPalette);
        return new ThemeSpec
        {
            CardBg = bg, CardBorder = Gradient("#59FFFFFF", "#14FFFFFF"), Radius = new(26), CardEffect = glow,
            Text = B("#FFFFFFFF"), Text2 = B("#D9FFFFFF"), Label = B("#E6FFFFFF"),
            Accent = accent, OnAccent = B("#FF101114"), Track = B("#33FFFFFF"),
            Cpu = cpu, Ram = accent, Gpu = gpu, Hover = B("#26FFFFFF"), ButtonBg = B("#1FFFFFFF"),
            ClockText = B("#FFFFFFFF"), ClockEffect = clockGlow,
        };
    }

    private static (Brush Bg, SolidColorBrush Accent, SolidColorBrush Cpu, SolidColorBrush Gpu, DropShadowEffect Glow, DropShadowEffect ClockGlow)
        AuroraValues(Color[] palette)
    {
        var a = palette[0];
        var b = palette.Length > 1 ? palette[1] : a;
        var c = palette.Length > 2 ? palette[2] : a;
        var bg = new LinearGradientBrush(Darken(a, 0.42, 0xE6), Darken(b, 0.5, 0xE6), new Point(0, 0), new Point(1, 1));
        bg.Freeze();
        var glow = new DropShadowEffect { Color = a, BlurRadius = 30, ShadowDepth = 0, Opacity = 0.6 };
        glow.Freeze();
        var clockGlow = new DropShadowEffect { Color = a, BlurRadius = 30, ShadowDepth = 0, Opacity = 0.9 };
        clockGlow.Freeze();
        return (bg, Solid(Lighten(a, 0.45)), Solid(Lighten(b, 0.45)), Solid(Lighten(c, 0.7)), glow, clockGlow);
    }

    private static SolidColorBrush Solid(Color c, double opacity = 1)
    {
        var s = new SolidColorBrush(c) { Opacity = opacity };
        s.Freeze();
        return s;
    }

    /// <summary>Färbt den Stil "Cover-Farben" in die Farben des aktuellen Album-Covers um (neue Objekte austauschen).</summary>
    public static void UpdateAurora(Color[] palette)
    {
        if (palette.Length == 0) return;
        _auroraPalette = palette;
        if (!Cache.TryGetValue("aurora", out var d)) return; // wird beim ersten Benutzen mit diesen Farben gebaut
        var (bg, accent, cpu, gpu, glow, clockGlow) = AuroraValues(palette);
        d["DeskCardBg"] = bg;
        d["DeskAccent"] = accent;
        d["DeskRam"] = accent;
        d["DeskCpu"] = cpu;
        d["DeskGpu"] = gpu;
        d["DeskCpuFill"] = Solid(cpu.Color, 0.18);
        d["DeskRamFill"] = Solid(accent.Color, 0.14);
        d["DeskCardFx"] = glow;
        d["DeskClockFx"] = clockGlow;
    }

    // ------------------------------------------------------------------ Helfer

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static SolidColorBrush B(string hex)
    {
        var b = new SolidColorBrush(C(hex));
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush Gradient(string from, string to)
    {
        var g = new LinearGradientBrush(C(from), C(to), new Point(0, 0), new Point(1, 1));
        g.Freeze();
        return g;
    }

    private static DropShadowEffect Shadow(Color c, double blur, double depth, double opacity)
    {
        var e = new DropShadowEffect { Color = c, BlurRadius = blur, ShadowDepth = depth, Direction = 270, Opacity = opacity };
        e.Freeze();
        return e;
    }

    private static Brush Faded(Brush b, double opacity)
    {
        if (b is not SolidColorBrush s) return b;
        if (!s.IsFrozen)
        {
            // Live-Farbe (Cover-Farben): mitlaufende Kopie mit halber Deckkraft
            var live = new SolidColorBrush(s.Color) { Opacity = opacity };
            s.Changed += (_, _) => live.Color = s.Color;
            return live;
        }
        var f = new SolidColorBrush(s.Color) { Opacity = opacity };
        f.Freeze();
        return f;
    }

    private static Color Darken(Color c, double factor, byte alpha) =>
        Color.FromArgb(alpha, (byte)(c.R * factor), (byte)(c.G * factor), (byte)(c.B * factor));

    private static Color Lighten(Color c, double amount) => Color.FromRgb(
        (byte)(c.R + (255 - c.R) * amount), (byte)(c.G + (255 - c.G) * amount), (byte)(c.B + (255 - c.B) * amount));
}
