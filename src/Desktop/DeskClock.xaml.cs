using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace TaskDock.Desktop;

/// <summary>
/// Große Desktop-Uhr in mehreren Designs. Alle Farben und Schriften kommen aus dem gewählten Widget-Stil
/// (DeskClockText, DeskAccent, DeskTimeFont …), darum passt jedes Design zu jedem Stil.
/// </summary>
public partial class DeskClock : UserControl
{
    public static readonly (string Id, string Name)[] Designs =
    {
        ("standard", "Standard"),
        ("analog", "Analog"),
        ("flip", "Flip-Uhr"),
        ("wort", "Wortuhr"),
        ("ringe", "Ringe"),
        ("stapel", "Gestapelt"),
        ("segment", "LED-Segmente"),
        ("binaer", "Binär"),
    };

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Action<DateTime>? _update;
    private string _design = "standard";

    public DeskClock()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => _update?.Invoke(DateTime.Now);
        Design = "standard";
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => _timer.Stop();
    }

    /// <summary>Aktuelles Design (Kennung aus <see cref="Designs"/>).</summary>
    public string Design
    {
        get => _design;
        set
        {
            _design = Designs.Any(d => d.Id == value) ? value : "standard";
            Host.Content = _design switch
            {
                "analog" => BuildAnalog(),
                "flip" => BuildFlip(),
                "wort" => BuildWords(),
                "ringe" => BuildRings(),
                "stapel" => BuildStacked(),
                "segment" => BuildSegments(),
                "binaer" => BuildBinary(),
                _ => BuildStandard(),
            };
            _update?.Invoke(DateTime.Now);
        }
    }

    // ------------------------------------------------------------------ Bausteine

    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    private static TextBlock Text(double size, string brush = "DeskClockText", string font = "DeskFont", FontWeight? weight = null, double opacity = 1)
    {
        var t = new TextBlock { FontSize = size, Opacity = opacity, Typography = { NumeralAlignment = FontNumeralAlignment.Tabular } };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        t.SetResourceReference(TextBlock.FontFamilyProperty, font);
        if (weight is { } w) t.FontWeight = w;
        else if (font == "DeskTimeFont") t.SetResourceReference(TextBlock.FontWeightProperty, "DeskTimeWeight");
        return t;
    }

    private static T Themed<T>(T shape, string? fill = null, string? stroke = null) where T : Shape
    {
        if (fill != null) shape.SetResourceReference(Shape.FillProperty, fill);
        if (stroke != null) shape.SetResourceReference(Shape.StrokeProperty, stroke);
        return shape;
    }

    private static string Greeting(DateTime now) => now.Hour switch
    {
        >= 5 and < 11 => "Guten Morgen",
        >= 11 and < 17 => "Guten Tag",
        >= 17 and < 22 => "Guten Abend",
        _ => "Gute Nacht",
    };

    /// <summary>Uhrzeit ohne AM/PM und das AM/PM getrennt (je nach Windows-Einstellung 12/24 Stunden).</summary>
    private static (string Time, string Suffix) SplitTime(DateTime now)
    {
        string time = now.ToString("t", Culture), suffix = "";
        foreach (var d in new[] { Culture.DateTimeFormat.AMDesignator, Culture.DateTimeFormat.PMDesignator })
        {
            if (!string.IsNullOrEmpty(d) && time.EndsWith(d, StringComparison.Ordinal))
            {
                suffix = d;
                time = time[..^d.Length].Trim();
            }
        }
        return (time, suffix);
    }

    private static bool Uses24h => !Culture.DateTimeFormat.ShortTimePattern.Contains('h');

    private static int DisplayHour(DateTime now) => Uses24h ? now.Hour : (now.Hour % 12 == 0 ? 12 : now.Hour % 12);

    // ------------------------------------------------------------------ Standard

    private FrameworkElement BuildStandard()
    {
        var greeting = Text(22, weight: FontWeights.SemiBold, opacity: 0.85);
        var time = Text(118, font: "DeskTimeFont");
        time.Margin = new Thickness(-5, -14, 0, -12);
        var main = new System.Windows.Documents.Run();
        var suffix = new System.Windows.Documents.Run { FontSize = 36, FontWeight = FontWeights.Normal };
        time.Inlines.Add(main);
        time.Inlines.Add(suffix);
        var date = Text(24, opacity: 0.9);
        var panel = new StackPanel();
        panel.Children.Add(greeting);
        panel.Children.Add(time);
        panel.Children.Add(date);
        _update = now =>
        {
            var (t, s) = SplitTime(now);
            main.Text = t;
            suffix.Text = s.Length > 0 ? " " + s : "";
            date.Text = now.ToString("D", Culture);
            greeting.Text = Greeting(now);
        };
        return panel;
    }

    // ------------------------------------------------------------------ Analog

    private FrameworkElement BuildAnalog()
    {
        const double size = 250, c = size / 2;
        var canvas = new Canvas { Width = size, Height = size };
        var face = Themed(new Ellipse { Width = size, Height = size, StrokeThickness = 2, Opacity = 0.9 }, fill: "DeskTrack", stroke: "DeskTrack");
        canvas.Children.Add(face);
        for (int i = 0; i < 60; i++)
        {
            bool hour = i % 5 == 0;
            var tick = Themed(new Line
            {
                X1 = c, Y1 = 10, X2 = c, Y2 = hour ? 28 : 17,
                StrokeThickness = hour ? 4 : 1.5,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Opacity = hour ? 0.95 : 0.4,
                RenderTransform = new RotateTransform(i * 6, c, c),
            }, stroke: "DeskClockText");
            canvas.Children.Add(tick);
        }
        Line Hand(double length, double thickness, string brush, double back = 14)
        {
            var hand = Themed(new Line
            {
                X1 = c, Y1 = c + back, X2 = c, Y2 = c - length,
                StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                RenderTransform = new RotateTransform(0, c, c),
            }, stroke: brush);
            canvas.Children.Add(hand);
            return hand;
        }
        var hourHand = Hand(62, 7, "DeskClockText");
        var minuteHand = Hand(92, 4.5, "DeskClockText");
        var secondHand = Hand(104, 2, "DeskAccent", 22);
        var dot = Themed(new Ellipse { Width = 12, Height = 12 }, fill: "DeskAccent");
        Canvas.SetLeft(dot, c - 6);
        Canvas.SetTop(dot, c - 6);
        canvas.Children.Add(dot);

        var date = Text(19, opacity: 0.9);
        date.HorizontalAlignment = HorizontalAlignment.Center;
        date.Margin = new Thickness(0, 12, 0, 0);
        var panel = new StackPanel();
        panel.Children.Add(canvas);
        panel.Children.Add(date);

        _update = now =>
        {
            double seconds = now.TimeOfDay.TotalSeconds; // stetig wachsend → kein Rücksprung bei 59→0
            Rotate(hourHand, seconds / 120.0);            // 360° in 12 h
            Rotate(minuteHand, seconds / 10.0);           // 360° in 60 min
            Rotate(secondHand, Math.Floor(seconds) * 6, animate: true);
            date.Text = now.ToString("dddd, d. MMMM", Culture);
        };
        return panel;
    }

    private static void Rotate(Shape hand, double angle, bool animate = false)
    {
        if (hand.RenderTransform is not RotateTransform rt) return;
        if (!animate || Math.Abs(angle - rt.Angle) > 30)
        {
            rt.BeginAnimation(RotateTransform.AngleProperty, null);
            rt.Angle = angle;
            return;
        }
        // Kurzer, federnder Sekundensprung wie bei einer Quarzuhr
        rt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(angle, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut },
        });
    }

    // ------------------------------------------------------------------ Flip-Uhr

    private FrameworkElement BuildFlip()
    {
        (Border Card, TextBlock Digits) Card()
        {
            var digits = Text(108, font: "DeskTimeFont", weight: FontWeights.SemiBold);
            digits.HorizontalAlignment = HorizontalAlignment.Center;
            digits.VerticalAlignment = VerticalAlignment.Center;
            digits.Margin = new Thickness(0, -10, 0, -6);
            digits.RenderTransformOrigin = new Point(0.5, 0.5);
            digits.RenderTransform = new ScaleTransform(1, 1);
            var grid = new Grid();
            grid.Children.Add(digits);
            // Klapp-Linie in der Mitte
            var split = new Border { Height = 3, VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)) };
            grid.Children.Add(split);
            var card = new Border { Width = 150, Height = 150, CornerRadius = new CornerRadius(18), Child = grid, ClipToBounds = true };
            card.SetResourceReference(Border.BackgroundProperty, "DeskCardBg");
            return (card, digits);
        }
        var (hCard, hDigits) = Card();
        var (mCard, mDigits) = Card();
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(hCard);
        var colon = Text(64, font: "DeskTimeFont", opacity: 0.8);
        colon.Text = ":";
        colon.VerticalAlignment = VerticalAlignment.Center;
        colon.Margin = new Thickness(10, -14, 10, 0);
        row.Children.Add(colon);
        row.Children.Add(mCard);
        var suffix = Text(22, opacity: 0.8);
        suffix.VerticalAlignment = VerticalAlignment.Bottom;
        suffix.Margin = new Thickness(10, 0, 0, 6);
        row.Children.Add(suffix);
        var date = Text(22, opacity: 0.9);
        date.Margin = new Thickness(4, 12, 0, 0);
        var panel = new StackPanel();
        panel.Children.Add(row);
        panel.Children.Add(date);

        _update = now =>
        {
            Flip(hDigits, DisplayHour(now).ToString(Uses24h ? "00" : "0", Culture));
            Flip(mDigits, now.Minute.ToString("00", Culture));
            suffix.Text = Uses24h ? "" : (now.Hour < 12 ? Culture.DateTimeFormat.AMDesignator : Culture.DateTimeFormat.PMDesignator);
            colon.Opacity = now.Second % 2 == 0 ? 0.85 : 0.35;
            date.Text = now.ToString("dddd, d. MMMM", Culture);
        };
        return panel;
    }

    /// <summary>Ziffern umklappen: zusammenstauchen, neue Ziffer, wieder aufklappen.</summary>
    private static void Flip(TextBlock digits, string text)
    {
        if (digits.Text == text) return;
        if (string.IsNullOrEmpty(digits.Text) || digits.RenderTransform is not ScaleTransform scale)
        {
            digits.Text = text;
            return;
        }
        var close = new DoubleAnimation(0, TimeSpan.FromMilliseconds(110)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
        close.Completed += (_, _) =>
        {
            digits.Text = text;
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(170))
            {
                EasingFunction = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut },
            });
        };
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, close);
    }

    // ------------------------------------------------------------------ Wortuhr

    private static readonly string[] WordGrid =
    {
        "ESKISTAFÜNF",
        "ZEHNZWANZIG",
        "DREIVIERTEL",
        "VORFUNKNACH",
        "HALBAELFÜNF",
        "EINSXAMZWEI",
        "DREIPMJVIER",
        "SECHSNLACHT",
        "SIEBENZWÖLF",
        "ZEHNEUNKUHR",
    };

    private static readonly Dictionary<string, (int Row, int Col, int Len)> Words = new()
    {
        ["ES"] = (0, 0, 2), ["IST"] = (0, 3, 3), ["FÜNF_M"] = (0, 7, 4),
        ["ZEHN_M"] = (1, 0, 4), ["ZWANZIG"] = (1, 4, 7),
        ["VIERTEL"] = (2, 4, 7),
        ["VOR"] = (3, 0, 3), ["NACH"] = (3, 7, 4),
        ["HALB"] = (4, 0, 4), ["ELF"] = (4, 5, 3), ["FÜNF"] = (4, 7, 4),
        ["EIN"] = (5, 0, 3), ["EINS"] = (5, 0, 4), ["ZWEI"] = (5, 7, 4),
        ["DREI"] = (6, 0, 4), ["VIER"] = (6, 7, 4),
        ["SECHS"] = (7, 0, 5), ["ACHT"] = (7, 7, 4),
        ["SIEBEN"] = (8, 0, 6), ["ZWÖLF"] = (8, 6, 5),
        ["ZEHN"] = (9, 0, 4), ["NEUN"] = (9, 3, 4), ["UHR"] = (9, 8, 3),
    };

    private static readonly string[] HourWords = { "ZWÖLF", "EINS", "ZWEI", "DREI", "VIER", "FÜNF", "SECHS", "SIEBEN", "ACHT", "NEUN", "ZEHN", "ELF" };

    /// <summary>Welche Wörter leuchten (deutsche Wortuhr in 5-Minuten-Schritten).</summary>
    internal static List<string> WordsFor(DateTime now)
    {
        int step = now.Minute / 5, hour = now.Hour % 12, next = (hour + 1) % 12;
        var lit = new List<string> { "ES", "IST" };
        string H(int h) => HourWords[h];
        switch (step)
        {
            case 0: lit.Add(hour == 1 ? "EIN" : H(hour)); lit.Add("UHR"); break;
            case 1: lit.AddRange(new[] { "FÜNF_M", "NACH", H(hour) }); break;
            case 2: lit.AddRange(new[] { "ZEHN_M", "NACH", H(hour) }); break;
            case 3: lit.AddRange(new[] { "VIERTEL", "NACH", H(hour) }); break;
            case 4: lit.AddRange(new[] { "ZWANZIG", "NACH", H(hour) }); break;
            case 5: lit.AddRange(new[] { "FÜNF_M", "VOR", "HALB", H(next) }); break;
            case 6: lit.AddRange(new[] { "HALB", H(next) }); break;
            case 7: lit.AddRange(new[] { "FÜNF_M", "NACH", "HALB", H(next) }); break;
            case 8: lit.AddRange(new[] { "ZWANZIG", "VOR", H(next) }); break;
            case 9: lit.AddRange(new[] { "VIERTEL", "VOR", H(next) }); break;
            case 10: lit.AddRange(new[] { "ZEHN_M", "VOR", H(next) }); break;
            default: lit.AddRange(new[] { "FÜNF_M", "VOR", H(next) }); break;
        }
        return lit;
    }

    private FrameworkElement BuildWords()
    {
        var grid = new UniformGrid { Rows = WordGrid.Length, Columns = 11 };
        var cells = new TextBlock[WordGrid.Length, 11];
        for (int r = 0; r < WordGrid.Length; r++)
        for (int c = 0; c < 11; c++)
        {
            var t = Text(25, weight: FontWeights.SemiBold, opacity: 0.14);
            t.Text = WordGrid[r][c].ToString();
            t.Width = 34;
            t.Height = 38;
            t.TextAlignment = TextAlignment.Center;
            cells[r, c] = t;
            grid.Children.Add(t);
        }
        // Punkte für die Minuten zwischen den 5er-Schritten
        var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        var dotList = new List<Ellipse>();
        for (int i = 0; i < 4; i++)
        {
            var d = Themed(new Ellipse { Width = 9, Height = 9, Margin = new Thickness(6, 0, 6, 0), Opacity = 0.15 }, fill: "DeskClockText");
            dotList.Add(d);
            dots.Children.Add(d);
        }
        var panel = new StackPanel();
        panel.Children.Add(grid);
        panel.Children.Add(dots);

        _update = now =>
        {
            var lit = new bool[WordGrid.Length, 11];
            foreach (var w in WordsFor(now))
            {
                var (row, col, len) = Words[w];
                for (int i = 0; i < len; i++) lit[row, col + i] = true;
            }
            for (int r = 0; r < WordGrid.Length; r++)
            for (int c = 0; c < 11; c++)
                cells[r, c].Opacity = lit[r, c] ? 1 : 0.14;
            for (int i = 0; i < 4; i++) dotList[i].Opacity = i < now.Minute % 5 ? 1 : 0.15;
        };
        return panel;
    }

    // ------------------------------------------------------------------ Ringe

    private FrameworkElement BuildRings()
    {
        const double size = 250;
        var grid = new Grid { Width = size, Height = size };
        System.Windows.Shapes.Path Ring(double inset, double thickness, string brush)
        {
            var track = Themed(new Ellipse { Margin = new Thickness(inset), StrokeThickness = thickness, Opacity = 0.9 }, stroke: "DeskTrack");
            grid.Children.Add(track);
            var arc = Themed(new System.Windows.Shapes.Path { StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round }, stroke: brush);
            grid.Children.Add(arc);
            return arc;
        }
        var seconds = Ring(0, 10, "DeskAccent");
        var minutes = Ring(18, 10, "DeskCpu");
        var hours = Ring(36, 10, "DeskRam");
        var time = Text(48, font: "DeskTimeFont");
        time.HorizontalAlignment = HorizontalAlignment.Center;
        var date = Text(15, opacity: 0.85);
        date.HorizontalAlignment = HorizontalAlignment.Center;
        var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        center.Children.Add(time);
        center.Children.Add(date);
        grid.Children.Add(center);

        _update = now =>
        {
            seconds.Data = Arc(size, 0, 10, (now.Second + 1) / 60.0);
            minutes.Data = Arc(size, 18, 10, (now.Minute + now.Second / 60.0) / 60.0);
            hours.Data = Arc(size, 36, 10, (now.Hour % 12 + now.Minute / 60.0) / 12.0);
            time.Text = SplitTime(now).Time;
            date.Text = now.ToString("ddd, d. MMM", Culture);
        };
        return grid;
    }

    /// <summary>Kreisbogen im Uhrzeigersinn ab 12 Uhr (0 … 1) für einen Ring mit Abstand <paramref name="inset"/>.</summary>
    private static Geometry Arc(double size, double inset, double thickness, double fraction)
    {
        fraction = Math.Clamp(fraction, 0, 0.9999);
        if (fraction <= 0.001) return Geometry.Empty;
        double r = (size - 2 * inset - thickness) / 2, c = size / 2, angle = fraction * 2 * Math.PI;
        var figure = new PathFigure { StartPoint = new Point(c, c - r), IsFilled = false };
        figure.Segments.Add(new ArcSegment(new Point(c + r * Math.Sin(angle), c - r * Math.Cos(angle)), new Size(r, r), 0, angle > Math.PI, SweepDirection.Clockwise, true));
        var g = new PathGeometry(new[] { figure });
        g.Freeze();
        return g;
    }

    // ------------------------------------------------------------------ Gestapelt

    private FrameworkElement BuildStacked()
    {
        var hours = Text(150, font: "DeskTimeFont", weight: FontWeights.Bold);
        hours.Margin = new Thickness(-4, -30, 0, -40);
        var minutes = Text(150, brush: "DeskAccent", font: "DeskTimeFont", weight: FontWeights.Bold);
        minutes.Margin = new Thickness(-4, -30, 0, -26);
        var day = Text(22, weight: FontWeights.SemiBold);
        var date = Text(18, opacity: 0.8);
        var side = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(18, 0, 0, 20) };
        side.Children.Add(day);
        side.Children.Add(date);
        var stack = new StackPanel();
        stack.Children.Add(hours);
        stack.Children.Add(minutes);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(stack);
        row.Children.Add(side);

        _update = now =>
        {
            hours.Text = DisplayHour(now).ToString("00", Culture);
            minutes.Text = now.Minute.ToString("00", Culture);
            day.Text = now.ToString("dddd", Culture);
            date.Text = now.ToString("d. MMMM", Culture) + (Uses24h ? "" : " · " + (now.Hour < 12 ? Culture.DateTimeFormat.AMDesignator : Culture.DateTimeFormat.PMDesignator));
        };
        return row;
    }

    // ------------------------------------------------------------------ LED-Segmente

    private const double SegW = 58, SegH = 108, SegT = 11, SegGap = 2.5;
    private static readonly string[] SegmentsOf =
    {
        "abcdef", "bc", "abged", "abgcd", "fgbc", "afgcd", "afgedc", "abc", "abcdefg", "abcdfg",
    };

    private static Polygon Segment(char id)
    {
        double t2 = SegT / 2, w = SegW, h = SegH, g = SegGap;
        PointCollection Horizontal(double y) => new()
        {
            new(t2 + g, y), new(t2 + g + t2, y - t2), new(w - t2 - g - t2, y - t2), new(w - t2 - g, y),
            new(w - t2 - g - t2, y + t2), new(t2 + g + t2, y + t2),
        };
        PointCollection Vertical(double x, double y0, double y1) => new()
        {
            new(x, y0), new(x + t2, y0 + t2), new(x + t2, y1 - t2), new(x, y1), new(x - t2, y1 - t2), new(x - t2, y0 + t2),
        };
        var points = id switch
        {
            'a' => Horizontal(t2),
            'g' => Horizontal(h / 2),
            'd' => Horizontal(h - t2),
            'f' => Vertical(t2, t2 + g, h / 2 - g),
            'b' => Vertical(w - t2, t2 + g, h / 2 - g),
            'e' => Vertical(t2, h / 2 + g, h - t2 - g),
            _ => Vertical(w - t2, h / 2 + g, h - t2 - g), // c
        };
        return Themed(new Polygon { Points = points, Tag = id }, fill: "DeskAccent");
    }

    private FrameworkElement BuildSegments()
    {
        var digits = new List<Canvas>();
        Canvas Digit(double scale = 1)
        {
            var canvas = new Canvas { Width = SegW, Height = SegH, Margin = new Thickness(5, 0, 5, 0) };
            foreach (var s in "abcdefg") canvas.Children.Add(Segment(s));
            if (Math.Abs(scale - 1) > 0.01) canvas.LayoutTransform = new ScaleTransform(scale, scale);
            digits.Add(canvas);
            return canvas;
        }
        Ellipse Dot(double top)
        {
            var d = Themed(new Ellipse { Width = 11, Height = 11 }, fill: "DeskAccent");
            Canvas.SetLeft(d, 0);
            Canvas.SetTop(d, top);
            return d;
        }
        var colon = new Canvas { Width = 11, Height = SegH, Margin = new Thickness(6, 0, 6, 0) };
        var dot1 = Dot(SegH * 0.3);
        var dot2 = Dot(SegH * 0.62);
        colon.Children.Add(dot1);
        colon.Children.Add(dot2);
        var row = new StackPanel { Orientation = Orientation.Horizontal, RenderTransform = new SkewTransform(-7, 0), Margin = new Thickness(8, 0, 0, 0) };
        row.Children.Add(Digit());
        row.Children.Add(Digit());
        row.Children.Add(colon);
        row.Children.Add(Digit());
        row.Children.Add(Digit());
        var secTens = Digit(0.45);
        var secOnes = Digit(0.45);
        secTens.VerticalAlignment = secOnes.VerticalAlignment = VerticalAlignment.Bottom;
        row.Children.Add(secTens);
        row.Children.Add(secOnes);
        var date = Text(20, opacity: 0.85);
        date.Margin = new Thickness(4, 14, 0, 0);
        var panel = new StackPanel();
        panel.Children.Add(row);
        panel.Children.Add(date);

        _update = now =>
        {
            int h = DisplayHour(now);
            int[] values = { h / 10, h % 10, now.Minute / 10, now.Minute % 10, now.Second / 10, now.Second % 10 };
            for (int i = 0; i < digits.Count; i++)
            {
                var on = SegmentsOf[values[i]];
                bool blankLeadingZero = i == 0 && values[0] == 0 && !Uses24h;
                foreach (Polygon seg in digits[i].Children)
                    seg.Opacity = !blankLeadingZero && on.Contains((char)seg.Tag) ? 1 : 0.07; // aus = schwacher Schimmer
            }
            dot1.Opacity = dot2.Opacity = now.Second % 2 == 0 ? 1 : 0.25;
            date.Text = now.ToString("dddd, d. MMMM", Culture);
        };
        return panel;
    }

    // ------------------------------------------------------------------ Binär

    private FrameworkElement BuildBinary()
    {
        int[] bits = { 2, 4, 3, 4, 3, 4 }; // Zehner/Einer von Stunde, Minute, Sekunde
        var columns = new List<List<Ellipse>>();
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        for (int c = 0; c < bits.Length; c++)
        {
            var col = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(c % 2 == 0 && c > 0 ? 18 : 5, 0, 5, 0) };
            var list = new List<Ellipse>();
            for (int b = bits[c] - 1; b >= 0; b--)
            {
                var dot = Themed(new Ellipse { Width = 26, Height = 26, Margin = new Thickness(0, 5, 0, 5), Tag = 1 << b }, fill: "DeskAccent");
                list.Add(dot);
                col.Children.Add(dot);
            }
            columns.Add(list);
            row.Children.Add(col);
        }
        var label = Text(26, font: "DeskTimeFont");
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.Margin = new Thickness(0, 12, 0, 0);
        var date = Text(16, opacity: 0.8);
        date.HorizontalAlignment = HorizontalAlignment.Center;
        var panel = new StackPanel();
        panel.Children.Add(row);
        panel.Children.Add(label);
        panel.Children.Add(date);

        _update = now =>
        {
            int[] values = { now.Hour / 10, now.Hour % 10, now.Minute / 10, now.Minute % 10, now.Second / 10, now.Second % 10 };
            for (int c = 0; c < columns.Count; c++)
                foreach (var dot in columns[c])
                    dot.Opacity = (values[c] & (int)dot.Tag) != 0 ? 1 : 0.13;
            label.Text = now.ToString("HH:mm:ss", Culture);
            date.Text = now.ToString("dddd, d. MMMM", Culture);
        };
        return panel;
    }
}
