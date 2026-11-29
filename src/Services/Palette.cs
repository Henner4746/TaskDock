using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TaskDock.Services;

/// <summary>Holt kräftige Leitfarben aus einem Album-Cover.</summary>
internal static class Palette
{
    public static readonly Color[] Default =
    {
        Color.FromRgb(0x5B, 0x3C, 0xC4), Color.FromRgb(0x1F, 0x8E, 0xF1), Color.FromRgb(0xE0, 0x4E, 0x8B), Color.FromRgb(0x14, 0xB8, 0xA6),
    };

    public static Color[] FromImage(BitmapSource? source, int count = 4)
    {
        if (source == null || source.PixelWidth < 2 || source.PixelHeight < 2) return Default;
        try
        {
            const int size = 32;
            var scaled = new TransformedBitmap(source, new ScaleTransform((double)size / source.PixelWidth, (double)size / source.PixelHeight));
            var bgra = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight;
            var px = new byte[w * h * 4];
            bgra.CopyPixels(px, w * 4, 0);

            // Pixel nach Farbton in 12 Töpfe sortieren, kräftige Farben zählen mehr
            const int buckets = 12;
            var weight = new double[buckets];
            var sumR = new double[buckets];
            var sumG = new double[buckets];
            var sumB = new double[buckets];
            for (int i = 0; i < px.Length; i += 4)
            {
                byte b = px[i], g = px[i + 1], r = px[i + 2];
                var (hue, sat, val) = ToHsv(r, g, b);
                if (val < 0.12) continue;
                double wgt = 0.05 + sat * sat * val;
                int k = (int)(hue / 360.0 * buckets) % buckets;
                weight[k] += wgt;
                sumR[k] += r * wgt;
                sumG[k] += g * wgt;
                sumB[k] += b * wgt;
            }

            var picks = Enumerable.Range(0, buckets)
                .Where(k => weight[k] > 0)
                .OrderByDescending(k => weight[k])
                .Take(count)
                .Select(k => Vivid(Color.FromRgb((byte)(sumR[k] / weight[k]), (byte)(sumG[k] / weight[k]), (byte)(sumB[k] / weight[k]))))
                .ToList();
            if (picks.Count == 0) return Default;

            // Zu wenige Farben? Mit Varianten der Hauptfarbe auffüllen
            var main = picks[0];
            var (mh, ms, mv) = ToHsv(main.R, main.G, main.B);
            int n = 1;
            while (picks.Count < count)
                picks.Add(FromHsv((mh + 35 * n++) % 360, Math.Max(0.45, ms), Math.Clamp(mv * 0.85, 0.4, 0.85)));
            return picks.ToArray();
        }
        catch { return Default; }
    }

    /// <summary>Sehr dunkle Variante als Grundfarbe des Hintergrunds.</summary>
    public static Color Dark(Color c, double value = 0.10)
    {
        var (h, s, _) = ToHsv(c.R, c.G, c.B);
        return FromHsv(h, Math.Min(0.75, s), value);
    }

    private static Color Vivid(Color c)
    {
        var (h, s, v) = ToHsv(c.R, c.G, c.B);
        return FromHsv(h, Math.Clamp(s * 1.5, 0.6, 1.0), Math.Clamp(v * 1.1, 0.6, 0.95));
    }

    private static (double H, double S, double V) ToHsv(byte r, byte g, byte b)
    {
        double rf = r / 255.0, gf = g / 255.0, bf = b / 255.0;
        double max = Math.Max(rf, Math.Max(gf, bf)), min = Math.Min(rf, Math.Min(gf, bf)), d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == rf) h = 60 * (((gf - bf) / d) % 6);
            else if (max == gf) h = 60 * ((bf - rf) / d + 2);
            else h = 60 * ((rf - gf) / d + 4);
        }
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }

    private static Color FromHsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }
}
