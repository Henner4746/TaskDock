using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Shapes = System.Windows.Shapes;

namespace TaskDock.Desktop;

public enum LyricStyle { Float, Words, Sky, Beat, Neon, Poster, Mix }

/// <summary>Zeichnet die aktuelle Songtext-Zeile in einem von mehreren animierten Stilen.</summary>
internal sealed class LyricsRenderer
{
    public static readonly (LyricStyle Style, string Id, string Name)[] Styles =
    {
        (LyricStyle.Float, "float", "Schweben"),
        (LyricStyle.Words, "words", "Wort für Wort"),
        (LyricStyle.Sky, "sky", "Sternenhimmel"),
        (LyricStyle.Beat, "beat", "Beat"),
        (LyricStyle.Neon, "neon", "Neon"),
        (LyricStyle.Poster, "poster", "Poster"),
        (LyricStyle.Mix, "mix", "Zufall (jede Zeile anders)"),
    };

    public static LyricStyle Parse(string? id)
    {
        foreach (var s in Styles) if (s.Id == id) return s.Style;
        return LyricStyle.Words;
    }

    public static double SizeFactor(string? id) => id switch { "s" => 0.75, "l" => 1.35, _ => 1.0 };

    private sealed class Word
    {
        public FrameworkElement El = null!;
        public TranslateTransform Fly = new();
        public TranslateTransform Drift = new();
        public DropShadowEffect? Glow;
        public double Phase, SpeedX, SpeedY, DirX, DirY;
    }

    private sealed class Line
    {
        public FrameworkElement Root = null!;
        public LyricStyle Style;
        public ScaleTransform Pulse = new(1, 1);
        public ScaleTransform Pop = new(1, 1);
        public TranslateTransform Move = new();
        public TranslateTransform Shake = new();
        public DropShadowEffect? Glow;
        public List<Word> Words = new();
        public double Start;
        public bool Ready;
    }

    private static readonly FontFamily Ui = new("Segoe UI");
    private static readonly FontFamily Black = new("Segoe UI Black, Segoe UI");
    private static readonly FontFamily NeonFont = new("Bahnschrift, Segoe UI");

    private readonly Canvas _layer;
    private readonly Random _rng = new();
    private Color _accent = Color.FromRgb(0x60, 0xCD, 0xFF), _accent2 = Color.FromRgb(0xE0, 0x4E, 0x8B);
    private LyricStyle _lastMix = LyricStyle.Float;
    private Line? _current;

    public LyricsRenderer(Canvas layer) => _layer = layer;

    public LyricStyle Style { get; set; } = LyricStyle.Words;
    public double Size { get; set; } = 1;
    /// <summary>Eigene Schrift (null = passend zum Stil).</summary>
    public FontFamily? Font { get; set; }

    public static readonly (string Id, string Name, string? Family)[] Fonts =
    {
        ("auto", "Passend zum Stil", null),
        ("modern", "Modern", "Segoe UI Variable Display, Segoe UI"),
        ("fett", "Fett", "Segoe UI Black, Segoe UI"),
        ("technik", "Technik", "Bahnschrift, Segoe UI"),
        ("rund", "Rund", "Arial Rounded MT Bold, Segoe UI"),
        ("klassisch", "Klassisch", "Georgia, Times New Roman"),
        ("elegant", "Elegant", "Gabriola, Georgia"),
        ("hand", "Handschrift", "Ink Free, Segoe Print"),
        ("schreib", "Schreibschrift", "Segoe Script, Lucida Handwriting"),
        ("comic", "Comic", "Comic Sans MS, Segoe Print"),
        ("code", "Code", "Cascadia Code, Consolas"),
        ("poster", "Poster", "Impact, Segoe UI Black"),
        ("retro", "Retro", "Bauhaus 93, Bahnschrift"),
    };

    public static FontFamily? ParseFont(string? id) =>
        Fonts.FirstOrDefault(f => f.Id == id).Family is { } family ? new FontFamily(family) : null;
    public string? CurrentText { get; private set; }

    public void SetColors(Color accent, Color accent2)
    {
        _accent = accent;
        _accent2 = accent2;
    }

    private double W => _layer.ActualWidth;
    private double H => _layer.ActualHeight;
    private double BaseSize => Math.Clamp(W / 40, 34, 72) * Size;

    // ------------------------------------------------------------------ Anzeigen

    public void Show(string text, TimeSpan duration, double now)
    {
        FadeOut();
        CurrentText = text;
        if (string.IsNullOrWhiteSpace(text) || W < 10) return;

        var style = Style;
        if (style == LyricStyle.Mix)
        {
            do style = (LyricStyle)_rng.Next(0, 6); while (style == _lastMix);
            _lastMix = style;
        }
        double dur = Math.Clamp(duration.TotalSeconds, 0.8, 8);
        var line = style switch
        {
            LyricStyle.Float => BuildFloat(text),
            LyricStyle.Sky => BuildSky(text, dur),
            LyricStyle.Beat => BuildBeat(text),
            LyricStyle.Neon => BuildNeon(text),
            LyricStyle.Poster => BuildPoster(text, dur),
            _ => BuildWords(text, dur),
        };
        line.Style = style;
        line.Start = now;
        _current = line;
    }

    /// <summary>Bild für Bild: Bass-Puls, Leuchten, Treiben.</summary>
    public void Update(double bass, double now)
    {
        var l = _current;
        if (l == null) return;
        double age = now - l.Start;
        switch (l.Style)
        {
            case LyricStyle.Float:
                SetPulse(l, 1 + 0.07 * bass);
                if (l.Glow != null) l.Glow.BlurRadius = 26 + 34 * bass;
                break;
            case LyricStyle.Words:
                SetPulse(l, 1 + 0.06 * bass);
                foreach (var w in l.Words) if (w.Glow != null) w.Glow.BlurRadius = 16 + 26 * bass;
                break;
            case LyricStyle.Sky:
                SetPulse(l, 1 + 0.03 * bass);
                foreach (var w in l.Words)
                {
                    w.Drift.X = Math.Sin(now * w.SpeedX + w.Phase) * 12;
                    w.Drift.Y = Math.Cos(now * w.SpeedY + w.Phase) * 8 - age * 5;
                    if (w.Glow != null)
                    {
                        w.Glow.BlurRadius = 12 + 26 * bass + 6 * Math.Sin(now * 3 + w.Phase);
                        w.Glow.Opacity = 0.7 + 0.3 * Math.Abs(Math.Sin(now * 1.7 + w.Phase));
                    }
                }
                break;
            case LyricStyle.Beat:
                SetPulse(l, 1 + 0.22 * bass);
                if (bass > 0.7)
                {
                    l.Shake.X = (_rng.NextDouble() - 0.5) * 14 * bass;
                    l.Shake.Y = (_rng.NextDouble() - 0.5) * 9 * bass;
                }
                else
                {
                    l.Shake.X *= 0.6;
                    l.Shake.Y *= 0.6;
                }
                if (l.Glow != null)
                {
                    l.Glow.BlurRadius = 20 + 60 * bass;
                    l.Glow.Color = Lerp(_accent, _accent2, (Math.Sin(now * 1.6) + 1) / 2);
                }
                break;
            case LyricStyle.Neon:
                SetPulse(l, 1 + 0.035 * bass);
                if (l.Glow != null)
                {
                    l.Glow.BlurRadius = 18 + 42 * bass;
                    l.Glow.Opacity = 0.75 + 0.25 * bass;
                }
                if (l.Ready) l.Root.Opacity = _rng.NextDouble() < 0.012 ? 0.55 : 1; // kurzes Neon-Flackern
                break;
            case LyricStyle.Poster:
                SetPulse(l, 1 + 0.05 * bass);
                if (l.Glow != null) l.Glow.BlurRadius = 18 + 34 * bass;
                break;
        }
    }

    /// <summary>Aktuelle Zeile verabschieden (Animation je nach Stil).</summary>
    public void FadeOut()
    {
        var l = _current;
        _current = null;
        CurrentText = null;
        if (l == null) return;
        var root = l.Root;
        root.BeginAnimation(UIElement.OpacityProperty, null);
        double ms = 1100;

        switch (l.Style)
        {
            case LyricStyle.Beat:
                ms = 280;
                Animate(l.Pop, ScaleTransform.ScaleXProperty, 0.6, ms);
                Animate(l.Pop, ScaleTransform.ScaleYProperty, 0.6, ms);
                break;
            case LyricStyle.Neon:
                ms = 360;
                var off = new DoubleAnimationUsingKeyFrames();
                off.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.3, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70))));
                off.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.9, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150))));
                off.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.15, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(230))));
                off.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
                off.Completed += (_, _) => _layer.Children.Remove(root);
                root.BeginAnimation(UIElement.OpacityProperty, off);
                return;
            case LyricStyle.Sky:
                ms = 1000;
                foreach (var w in l.Words)
                {
                    Animate(w.Fly, TranslateTransform.XProperty, w.DirX * 240, ms, new CubicEase { EasingMode = EasingMode.EaseIn });
                    Animate(w.Fly, TranslateTransform.YProperty, w.DirY * 240, ms, new CubicEase { EasingMode = EasingMode.EaseIn });
                }
                break;
            case LyricStyle.Poster:
                ms = 650;
                int i = 0;
                foreach (var w in l.Words)
                {
                    double dir = i++ % 2 == 0 ? 1 : -1;
                    Animate(w.Fly, TranslateTransform.XProperty, dir * W * 0.3, ms, new CubicEase { EasingMode = EasingMode.EaseIn });
                }
                break;
            default:
                Animate(l.Move, TranslateTransform.YProperty, l.Move.Y - 90, 1300, new CubicEase { EasingMode = EasingMode.EaseIn });
                Animate(l.Pop, ScaleTransform.ScaleXProperty, 1.08, 1300);
                Animate(l.Pop, ScaleTransform.ScaleYProperty, 1.08, 1300);
                break;
        }

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(ms));
        fade.Completed += (_, _) => _layer.Children.Remove(root);
        root.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    public void Clear()
    {
        _current = null;
        CurrentText = null;
        _layer.Children.Clear();
    }

    // ------------------------------------------------------------------ Stile

    /// <summary>Schweben: Zeile poppt auf, neigt sich leicht und treibt nach oben.</summary>
    private Line BuildFloat(string text)
    {
        var line = new Line { Pop = new ScaleTransform(0.72, 0.72), Move = new TranslateTransform(0, 40) };
        var tb = MakeText(text, BaseSize, FontWeights.Bold, Font ?? Ui);
        tb.TextWrapping = TextWrapping.Wrap;
        tb.TextAlignment = TextAlignment.Center;
        tb.MaxWidth = W * 0.5;
        line.Glow = MakeGlow(_accent, 30);
        tb.Effect = line.Glow;
        var size = MeasureEl(tb, W * 0.5);
        Place(tb, (W - size.Width) / 2 + (Rnd() - 0.5) * W * 0.12, H * (0.24 + Rnd() * 0.16));
        Attach(line, tb, new RotateTransform((Rnd() - 0.5) * 5));

        tb.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)));
        var pop = new DoubleAnimation(1, TimeSpan.FromMilliseconds(520)) { EasingFunction = new BackEase { Amplitude = 0.45, EasingMode = EasingMode.EaseOut } };
        line.Pop.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        line.Pop.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        var drift = new DoubleAnimationUsingKeyFrames();
        drift.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(600)), new CubicEase { EasingMode = EasingMode.EaseOut }));
        drift.KeyFrames.Add(new LinearDoubleKeyFrame(-28, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(7))));
        line.Move.BeginAnimation(TranslateTransform.YProperty, drift);
        return line;
    }

    /// <summary>Wort für Wort: jedes Wort hüpft einzeln rein und leuchtet kurz in der Cover-Farbe.</summary>
    private Line BuildWords(string text, double dur)
    {
        var line = new Line();
        var words = SplitWords(text);
        double size = BaseSize;
        var layout = LayoutRows(words, _ => size, FontWeights.Bold, Font ?? Ui, W * 0.55, 1.12, 0.3);
        var canvas = new Canvas { Width = layout.Width, Height = layout.Height };
        double per = Math.Min(0.42, dur * 0.7 / Math.Max(1, words.Length));
        var light = Lighten(_accent, 0.35);

        for (int i = 0; i < layout.Items.Count; i++)
        {
            var (tb, x, y) = layout.Items[i];
            var brush = new SolidColorBrush(light);
            tb.Foreground = brush;
            var glow = MakeGlow(_accent, 18, 0.85);
            tb.Effect = glow;
            tb.Opacity = 0;
            var sc = new ScaleTransform(0.2, 0.2);
            var tr = new TranslateTransform(0, 26);
            tb.RenderTransformOrigin = new Point(0.5, 0.5);
            tb.RenderTransform = Group(sc, tr);
            Place(tb, x, y);
            canvas.Children.Add(tb);
            line.Words.Add(new Word { El = tb, Glow = glow });

            var begin = TimeSpan.FromSeconds(i * per);
            tb.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)) { BeginTime = begin });
            var pop = new DoubleAnimation(1, TimeSpan.FromMilliseconds(450)) { BeginTime = begin, EasingFunction = new BackEase { Amplitude = 0.9, EasingMode = EasingMode.EaseOut } };
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(320)) { BeginTime = begin, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Colors.White, TimeSpan.FromMilliseconds(700)) { BeginTime = begin + TimeSpan.FromMilliseconds(180) });
        }
        Place(canvas, (W - layout.Width) / 2, H * 0.3 - layout.Height / 2 + (Rnd() - 0.5) * H * 0.08);
        Attach(line, canvas);
        return line;
    }

    /// <summary>Sternenhimmel: Wörter fliegen von überall herein, verteilen sich schräg, treiben und funkeln.</summary>
    private Line BuildSky(string text, double dur)
    {
        var line = new Line();
        var words = SplitWords(text);
        var sizes = words.Select(_ => BaseSize * (0.8 + Rnd() * 0.55)).ToArray();
        var layout = LayoutRows(words, i => sizes[i], FontWeights.SemiBold, Font ?? Ui, W * 0.6, 1.6, 0.85);
        var canvas = new Canvas { Width = layout.Width, Height = layout.Height };
        double per = Math.Min(0.28, dur * 0.5 / Math.Max(1, words.Length));
        double cx = layout.Width / 2, cy = layout.Height / 2;

        for (int i = 0; i < layout.Items.Count; i++)
        {
            var (tb, x, y) = layout.Items[i];
            x += (Rnd() - 0.5) * 24;
            y += (Rnd() - 0.5) * 40;
            var glow = MakeGlow(Lighten(_accent, 0.25), 16, 0.9);
            tb.Effect = glow;
            tb.Opacity = 0;
            double angle = (Rnd() - 0.5) * 20;
            var rot = new RotateTransform(angle + (Rnd() - 0.5) * 100);
            double theta = Rnd() * Math.PI * 2, dist = 350 + Rnd() * 300;
            var word = new Word
            {
                El = tb,
                Glow = glow,
                Fly = new TranslateTransform(Math.Cos(theta) * dist, Math.Sin(theta) * dist),
                Phase = Rnd() * 10,
                SpeedX = 0.4 + Rnd() * 0.5,
                SpeedY = 0.3 + Rnd() * 0.4,
            };
            double dx = x - cx, dy = y - cy, len = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            word.DirX = dx / len;
            word.DirY = dy / len - 0.4;
            tb.RenderTransformOrigin = new Point(0.5, 0.5);
            tb.RenderTransform = Group(rot, word.Fly, word.Drift);
            Place(tb, x, y);
            canvas.Children.Add(tb);
            line.Words.Add(word);

            var begin = TimeSpan.FromSeconds(i * per);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            tb.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(500)) { BeginTime = begin });
            word.Fly.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(900)) { BeginTime = begin, EasingFunction = ease });
            word.Fly.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(900)) { BeginTime = begin, EasingFunction = ease });
            rot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(angle, TimeSpan.FromMilliseconds(900)) { BeginTime = begin, EasingFunction = ease });
        }
        Place(canvas, (W - layout.Width) / 2, H * (0.18 + Rnd() * 0.08));
        Attach(line, canvas);
        return line;
    }

    /// <summary>Beat: große Zeile knallt rein, pumpt mit dem Bass, wackelt bei harten Beats.</summary>
    private Line BuildBeat(string text)
    {
        var line = new Line { Pop = new ScaleTransform(1.8, 1.8) };
        var tb = MakeText(text, BaseSize * 1.25, FontWeights.ExtraBold, Font ?? Ui);
        tb.TextWrapping = TextWrapping.Wrap;
        tb.TextAlignment = TextAlignment.Center;
        tb.MaxWidth = W * 0.62;
        line.Glow = MakeGlow(_accent, 30, 1);
        tb.Effect = line.Glow;
        var size = MeasureEl(tb, W * 0.62);
        Place(tb, (W - size.Width) / 2, H * 0.3 - size.Height / 2);
        Attach(line, tb);

        tb.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
        var slam = new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        line.Pop.BeginAnimation(ScaleTransform.ScaleXProperty, slam);
        line.Pop.BeginAnimation(ScaleTransform.ScaleYProperty, slam);
        return line;
    }

    /// <summary>Neon: leuchtende Konturschrift, die flackernd angeht und mit dem Bass glüht.</summary>
    private Line BuildNeon(string text)
    {
        var line = new Line();
        double maxWidth = W * 0.55;
        var typeface = new Typeface(Font ?? NeonFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        double ppd = VisualTreeHelper.GetDpi(_layer).PixelsPerDip;
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, BaseSize * 1.35, Brushes.White, ppd)
        {
            MaxTextWidth = maxWidth,
            TextAlignment = TextAlignment.Center,
        };
        var neon = Vivid(_accent);
        var path = new Shapes.Path
        {
            Data = ft.BuildGeometry(new Point(0, 0)),
            Stroke = new SolidColorBrush(neon),
            StrokeThickness = Math.Max(2, BaseSize / 20),
            StrokeLineJoin = PenLineJoin.Round,
            Fill = new SolidColorBrush(Lighten(neon, 0.82)),           // heller Kern wie bei einer Neonröhre
            Effect = MakeGlow(neon, 10, 1),                             // enger Glow direkt an der Röhre
        };
        line.Glow = MakeGlow(neon, 36, 1);                              // weiter Schein drumherum
        var canvas = new Canvas { Width = maxWidth, Height = ft.Height, Effect = line.Glow };
        canvas.Children.Add(path);
        Place(canvas, (W - maxWidth) / 2, H * (0.24 + Rnd() * 0.1));
        Attach(line, canvas);

        var on = new DoubleAnimationUsingKeyFrames();
        on.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        on.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.9, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(60))));
        on.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(130))));
        on.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(210))));
        on.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.35, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(290))));
        on.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380))));
        on.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_current, line)) return;
            canvas.BeginAnimation(UIElement.OpacityProperty, null);
            canvas.Opacity = 1;
            line.Ready = true;
        };
        canvas.BeginAnimation(UIElement.OpacityProperty, on);
        return line;
    }

    /// <summary>Poster: Zeile als Typo-Block aus großen und kleinen Zeilen, die abwechselnd hereinfahren.</summary>
    private Line BuildPoster(string text, double dur)
    {
        var line = new Line();
        var words = SplitWords(text);
        var rows = new List<(string Text, bool Big)>();
        var current = new List<string>();
        bool big = true;
        foreach (var w in words)
        {
            current.Add(w);
            int limit = big ? 10 : 18;
            if (string.Join(" ", current).Length >= limit)
            {
                rows.Add((string.Join(" ", current), big));
                current.Clear();
                big = !big;
            }
        }
        if (current.Count > 0) rows.Add((string.Join(" ", current), big));

        var canvas = new Canvas();
        double y = 0, maxW = 0;
        var light = Lighten(_accent, 0.4);
        int i = 0;
        double per = Math.Min(0.22, dur * 0.6 / Math.Max(1, rows.Count));
        foreach (var (rowText, isBig) in rows)
        {
            double size = BaseSize * (isBig ? 1.45 : 0.85);
            var tb = MakeText(isBig ? rowText.ToUpper(CultureInfo.CurrentCulture) : rowText, size,
                isBig ? FontWeights.Black : FontWeights.SemiBold, Font ?? (isBig ? Black : Ui));
            tb.Foreground = new SolidColorBrush(isBig ? Colors.White : light);
            var s = MeasureEl(tb, double.PositiveInfinity);
            var word = new Word { El = tb, Fly = new TranslateTransform((i % 2 == 0 ? -1 : 1) * W * 0.35, 0) };
            tb.RenderTransform = word.Fly;
            tb.Opacity = 0;
            Place(tb, 0, y);
            canvas.Children.Add(tb);
            line.Words.Add(word);

            var begin = TimeSpan.FromSeconds(i * per);
            tb.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(300)) { BeginTime = begin });
            word.Fly.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(560))
            {
                BeginTime = begin,
                EasingFunction = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut },
            });
            y += s.Height * (isBig ? 0.86 : 0.95);
            maxW = Math.Max(maxW, s.Width);
            i++;
        }
        canvas.Width = maxW;
        canvas.Height = y;
        line.Glow = MakeGlow(_accent, 24, 0.75);
        canvas.Effect = line.Glow;
        Place(canvas, (W - maxW) / 2 + (Rnd() - 0.5) * W * 0.08, H * 0.36 - y / 2);
        Attach(line, canvas);
        return line;
    }

    // ------------------------------------------------------------------ Helfer

    private sealed record RowLayout(List<(TextBlock Tb, double X, double Y)> Items, double Width, double Height);

    /// <summary>Verteilt Wörter auf zentrierte Zeilen.</summary>
    private RowLayout LayoutRows(string[] words, Func<int, double> sizeOf, FontWeight weight, FontFamily family,
                                 double maxWidth, double lineGap, double spaceFactor)
    {
        var measured = new List<(TextBlock Tb, Size S, double Space)>();
        for (int i = 0; i < words.Length; i++)
        {
            var tb = MakeText(words[i], sizeOf(i), weight, family);
            measured.Add((tb, MeasureEl(tb, double.PositiveInfinity), sizeOf(i) * spaceFactor));
        }

        var rows = new List<List<int>> { new() };
        double rowW = 0;
        for (int i = 0; i < measured.Count; i++)
        {
            double add = measured[i].S.Width + (rows[^1].Count > 0 ? measured[i].Space : 0);
            if (rows[^1].Count > 0 && rowW + add > maxWidth)
            {
                rows.Add(new List<int>());
                rowW = 0;
                add = measured[i].S.Width;
            }
            rows[^1].Add(i);
            rowW += add;
        }

        var rowWidths = rows.Select(r => r.Sum(i => measured[i].S.Width) + Math.Max(0, r.Count - 1) * (r.Count > 0 ? measured[r[0]].Space : 0)).ToList();
        double width = rowWidths.Count > 0 ? rowWidths.Max() : 0;
        var items = new List<(TextBlock, double, double)>();
        double y = 0;
        for (int r = 0; r < rows.Count; r++)
        {
            double rowH = rows[r].Count > 0 ? rows[r].Max(i => measured[i].S.Height) : 0;
            double x = (width - rowWidths[r]) / 2;
            foreach (var i in rows[r])
            {
                var (tb, s, space) = measured[i];
                items.Add((tb, x, y + (rowH - s.Height) / 2));
                x += s.Width + space;
            }
            y += rowH * lineGap;
        }
        return new RowLayout(items, Math.Max(1, width), Math.Max(1, y));
    }

    private void Attach(Line line, FrameworkElement root, Transform? extra = null)
    {
        line.Root = root;
        root.RenderTransformOrigin = new Point(0.5, 0.5);
        root.RenderTransform = extra != null
            ? Group(line.Pulse, line.Pop, extra, line.Move, line.Shake)
            : Group(line.Pulse, line.Pop, line.Move, line.Shake);
        _layer.Children.Add(root);
    }

    private static void SetPulse(Line l, double s)
    {
        l.Pulse.ScaleX = s;
        l.Pulse.ScaleY = s;
    }

    private static TransformGroup Group(params Transform[] transforms)
    {
        var g = new TransformGroup();
        foreach (var t in transforms) g.Children.Add(t);
        return g;
    }

    private static void Animate(Animatable target, DependencyProperty prop, double to, double ms, IEasingFunction? ease = null) =>
        ((IAnimatable)target).BeginAnimation(prop, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });

    private static TextBlock MakeText(string text, double size, FontWeight weight, FontFamily family) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight,
        FontFamily = family,
        Foreground = Brushes.White,
    };

    private static DropShadowEffect MakeGlow(Color c, double blur, double opacity = 0.95) =>
        new() { Color = c, BlurRadius = blur, ShadowDepth = 0, Opacity = opacity };

    private static Size MeasureEl(FrameworkElement el, double maxWidth)
    {
        el.Measure(new Size(maxWidth, double.PositiveInfinity));
        return el.DesiredSize;
    }

    private static void Place(UIElement el, double x, double y)
    {
        Canvas.SetLeft(el, x);
        Canvas.SetTop(el, y);
    }

    private static string[] SplitWords(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private double Rnd() => _rng.NextDouble();

    private static Color Lighten(Color c, double amount) => Color.FromRgb(
        (byte)(c.R + (255 - c.R) * amount), (byte)(c.G + (255 - c.G) * amount), (byte)(c.B + (255 - c.B) * amount));

    /// <summary>Kräftige, helle Variante einer Farbe (für Neon).</summary>
    private static Color Vivid(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        if (max - min < 0.08) return Color.FromRgb(0xFF, 0x4F, 0xD8); // graues Cover → Pink-Neon
        // auf volle Helligkeit strecken und Sättigung anheben
        double k = 1.0 / Math.Max(max, 0.01);
        r = Math.Pow(r * k, 1.6); g = Math.Pow(g * k, 1.6); b = Math.Pow(b * k, 1.6);
        return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }

    private static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
