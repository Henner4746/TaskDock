using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace TaskDock.Services;

/// <summary>
/// Weitere Songtext-Quellen (wie im Projekt "Lyrics in the Sky", MIT-Lizenz – ohne die Spracherkennung "Hörgenau"):
/// LyricsPlus, NetEase, Kugou, SyncLRC und Better Lyrics. Alle ohne Konto oder Schlüssel; geschickt werden nur
/// Titel, Interpret, Album und Länge. Sie werden gefragt, wenn LRCLIB keine eindeutige Fassung hat, und dienen
/// als Gegenprüfung: gewählt wird das Timing, das die meisten Quellen bestätigen.
/// </summary>
internal static class LyricsSources
{
    public sealed record Found(string Source, double Duration, List<LyricLine> Lines);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("TaskDock/1.0 (Windows desktop dock)");
        return c;
    }

    /// <summary>Fragt alle Quellen gleichzeitig (höchstens ~10 s) und gibt zurück, was gefunden wurde.</summary>
    public static async Task<List<Found>> SearchAllAsync(string title, string artist, string album, TimeSpan duration)
    {
        var tasks = new (string Name, Task<Found?> Task)[]
        {
            ("LyricsPlus", Guard("LyricsPlus", () => LyricsPlusAsync(title, artist, album, duration))),
            ("NetEase", Guard("NetEase", () => NeteaseAsync(title, artist, duration))),
            ("Kugou", Guard("Kugou", () => KugouAsync(title, artist, duration))),
            ("SyncLRC", Guard("SyncLRC", () => SyncLrcAsync(title, artist, album, duration))),
            ("Better Lyrics", Guard("Better Lyrics", () => BetterLyricsAsync(title, artist, album, duration))),
        };
        await Task.WhenAll(tasks.Select(t => t.Task));
        var found = tasks.Select(t => t.Task.Result).Where(f => f != null && f.Lines.Count(l => l.Text.Length > 0) >= 3).Select(f => f!).ToList();
        Log.Write($"Weitere Songtext-Quellen: {(found.Count == 0 ? "nichts" : string.Join(", ", found.Select(f => f.Source)))}");
        return found;
    }

    private static async Task<Found?> Guard(string name, Func<Task<Found?>> run)
    {
        try { return await run(); }
        catch (Exception ex)
        {
            Log.Write($"Songtext-Quelle {name}: {ex.GetType().Name} {ex.Message.Trim()}");
            return null;
        }
    }

    private static string E(string s) => Uri.EscapeDataString(s.Trim());
    private static int Sec(TimeSpan d) => (int)Math.Round(d.TotalSeconds);

    private static async Task<JsonDocument?> GetJson(string url)
    {
        using var resp = await Http.GetAsync(url);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
    }

    // ------------------------------------------------------------------ Titel vergleichen

    private static readonly Regex Feat = new(@"\s*[\(\[](feat\.?|ft\.?|featuring|explicit|clean)[^\)\]]*[\)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Brackets = new(@"\s*[\(\[][^\)\]]*[\)\]]", RegexOptions.Compiled);

    /// <summary>Titel ohne Zusätze ("(feat. …)", "- Remastered 2009" …).</summary>
    internal static string CoreTitle(string title)
    {
        var t = Feat.Replace(title, "");
        int dash = t.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0) t = t[..dash];
        return Brackets.Replace(t, "").Trim();
    }

    /// <summary>Erster Interpret ("A, B & C" → "A").</summary>
    internal static string PrimaryArtist(string artist)
    {
        var a = Regex.Split(artist, @",|&|;| x | feat\.? | ft\.? ", RegexOptions.IgnoreCase)[0].Trim();
        return a.Length > 0 ? a : artist.Trim();
    }

    private static string[] Words(string s) =>
        Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{N}\s]", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Gleicher Song? Mindestens die Hälfte der Titelwörter und ein Interpreten-Wort stimmen überein.</summary>
    internal static bool SameSong(string title, string artist, string hitTitle, string hitArtist)
    {
        var tw = Words(CoreTitle(title));
        var hw = Words(hitTitle).ToHashSet();
        if (tw.Length == 0 || tw.Count(hw.Contains) * 2 < tw.Length) return false;
        var aw = Words(artist).ToHashSet();
        return Words(hitArtist).Any(aw.Contains);
    }

    // ------------------------------------------------------------------ LyricsPlus (Apple Music / QQ über YouLy+)

    private static async Task<Found?> LyricsPlusAsync(string title, string artist, string album, TimeSpan duration)
    {
        var url = "https://lyricsplus.prjktla.my.id/v2/lyrics/get?title=" + E(CoreTitle(title)) + "&artist=" + E(artist)
                  + (string.IsNullOrWhiteSpace(album) ? "" : "&album=" + E(album)) + (Sec(duration) > 0 ? "&duration=" + Sec(duration) : "");
        using var doc = await GetJson(url);
        if (doc == null || !doc.RootElement.TryGetProperty("lyrics", out var lyrics) || lyrics.ValueKind != JsonValueKind.Array) return null;
        var lines = new List<LyricLine>();
        foreach (var l in lyrics.EnumerateArray())
        {
            if (l.TryGetProperty("syllabus", out var syl) && syl.ValueKind == JsonValueKind.Array && syl.GetArrayLength() > 0)
            {
                var sb = new StringBuilder();
                double? start = null;
                foreach (var s in syl.EnumerateArray())
                {
                    if (s.TryGetProperty("isBackground", out var bg) && bg.ValueKind == JsonValueKind.True) continue;
                    var text = s.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
                    if (start == null && s.TryGetProperty("time", out var tm) && tm.ValueKind == JsonValueKind.Number) start = tm.GetDouble();
                    sb.Append(text);
                }
                if (start != null) lines.Add(new LyricLine(TimeSpan.FromMilliseconds(start.Value), sb.ToString().Trim()));
            }
            else if (l.TryGetProperty("time", out var time) && time.ValueKind == JsonValueKind.Number)
            {
                lines.Add(new LyricLine(TimeSpan.FromMilliseconds(time.GetDouble()), l.TryGetProperty("text", out var t) ? (t.GetString() ?? "").Trim() : ""));
            }
        }
        lines.Sort((a, b) => a.Time.CompareTo(b.Time));
        return lines.Count > 0 ? new Found("LyricsPlus", duration.TotalSeconds, lines) : null;
    }

    // ------------------------------------------------------------------ NetEase Cloud Music

    private static readonly Regex CreditLine = new(@"^[^\s:：]{1,8}\s*[:：]", RegexOptions.Compiled);

    private static async Task<Found?> NeteaseAsync(string title, string artist, TimeSpan duration)
    {
        using var search = await GetJson("https://music.163.com/api/search/get?type=1&limit=10&s=" + E(PrimaryArtist(artist) + " " + CoreTitle(title)));
        if (search == null || !search.RootElement.TryGetProperty("result", out var result) || !result.TryGetProperty("songs", out var songs)) return null;
        var hits = new List<(long Id, double Dur)>();
        foreach (var s in songs.EnumerateArray())
        {
            var name = s.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var artists = s.TryGetProperty("artists", out var ar) ? string.Join(" ", ar.EnumerateArray().Select(a => a.TryGetProperty("name", out var an) ? an.GetString() : "")) : "";
            double dur = s.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() / 1000 : 0;
            if (!SameSong(title, artist, name, artists)) continue;
            if (dur > 0 && duration.TotalSeconds > 5 && Math.Abs(dur - duration.TotalSeconds) > 3) continue;
            hits.Add((s.GetProperty("id").GetInt64(), dur));
        }
        foreach (var (id, dur) in hits.OrderBy(h => Math.Abs(h.Dur - duration.TotalSeconds)).Take(2))
        {
            using var lyr = await GetJson($"https://music.163.com/api/song/lyric/v1?id={id}&lv=-1&yv=-1&tv=0&rv=0&kv=0");
            if (lyr == null || !lyr.RootElement.TryGetProperty("lrc", out var lrc) || !lrc.TryGetProperty("lyric", out var text)) continue;
            var lines = LyricsService.ParseLrc(text.GetString() ?? "")
                .Where(l => !CreditLine.IsMatch(l.Text) && !l.Text.StartsWith('{') && !IsTitleLine(l.Text, title)).ToList();
            if (lines.Count > 0) return new Found("NetEase", dur, lines);
        }
        return null;
    }

    /// <summary>Kopfzeile wie "Titel - Interpret", die manche Quellen vor den Text setzen.</summary>
    private static bool IsTitleLine(string text, string title) =>
        text.Contains(" - ", StringComparison.Ordinal) && text.Contains(CoreTitle(title), StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ Kugou

    private static async Task<Found?> KugouAsync(string title, string artist, TimeSpan duration)
    {
        var url = "https://lyrics.kugou.com/search?ver=1&man=yes&client=pc&keyword=" + E(PrimaryArtist(artist) + " - " + CoreTitle(title))
                  + (duration.TotalSeconds > 5 ? "&duration=" + (long)duration.TotalMilliseconds : "");
        using var search = await GetJson(url);
        if (search == null || !search.RootElement.TryGetProperty("candidates", out var cands)) return null;
        var hits = new List<(string Id, string Key, double Dur)>();
        foreach (var c in cands.EnumerateArray())
        {
            var song = c.TryGetProperty("song", out var s) ? s.GetString() ?? "" : "";
            var singer = c.TryGetProperty("singer", out var si) ? si.GetString() ?? "" : "";
            double dur = c.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() / 1000 : 0;
            if (!SameSong(title, artist, song, singer)) continue;
            if (dur > 0 && duration.TotalSeconds > 5 && Math.Abs(dur - duration.TotalSeconds) > 3) continue;
            var id = c.GetProperty("id").ToString();
            var key = c.TryGetProperty("accesskey", out var k) ? k.GetString() ?? "" : "";
            hits.Add((id, key, dur));
        }
        foreach (var (id, key, dur) in hits.Take(2))
        {
            // fmt=lrc liefert normales LRC (Base64) – ohne das verschlüsselte KRC-Format
            using var dl = await GetJson($"https://lyrics.kugou.com/download?ver=1&client=pc&id={E(id)}&accesskey={E(key)}&fmt=lrc&charset=utf8");
            if (dl == null || !dl.RootElement.TryGetProperty("content", out var content)) continue;
            var lrc = Encoding.UTF8.GetString(Convert.FromBase64String(content.GetString() ?? ""));
            var lines = LyricsService.ParseLrc(lrc).Where(l => !CreditLine.IsMatch(l.Text) && !IsTitleLine(l.Text, title)).ToList();
            if (lines.Count > 0) return new Found("Kugou", dur, lines);
        }
        return null;
    }

    // ------------------------------------------------------------------ SyncLRC

    private static readonly Regex WordTag = new(@"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>", RegexOptions.Compiled);

    private static async Task<Found?> SyncLrcAsync(string title, string artist, string album, TimeSpan duration)
    {
        var url = "https://api.synclrc.dev/lyrics?track=" + E(title) + "&artist=" + E(artist)
                  + (string.IsNullOrWhiteSpace(album) ? "" : "&album=" + E(album))
                  + (Sec(duration) > 0 ? "&duration=" + Sec(duration) : "") + "&type=karaoke&format=lrc";
        using var doc = await GetJson(url);
        if (doc == null || !doc.RootElement.TryGetProperty("lyrics", out var lyr) || lyr.ValueKind != JsonValueKind.String) return null;
        var lines = LyricsService.ParseLrc(WordTag.Replace(lyr.GetString() ?? "", ""))
            .Select(l => l with { Text = Regex.Replace(l.Text, @"\s+", " ").Trim() }).ToList();
        return lines.Count > 0 ? new Found("SyncLRC", duration.TotalSeconds, lines) : null;
    }

    // ------------------------------------------------------------------ Better Lyrics (TTML)

    private static async Task<Found?> BetterLyricsAsync(string title, string artist, string album, TimeSpan duration)
    {
        var url = "https://api.betterlyrics.org/getLyrics?s=" + E(title) + "&a=" + E(artist)
                  + (string.IsNullOrWhiteSpace(album) ? "" : "&al=" + E(album)) + (Sec(duration) > 0 ? "&d=" + Sec(duration) : "");
        using var doc = await GetJson(url);
        if (doc == null || !doc.RootElement.TryGetProperty("ttml", out var ttml) || ttml.ValueKind != JsonValueKind.String) return null;

        var xml = new XmlDocument { XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader(ttml.GetString() ?? ""), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            xml.Load(reader);
        var lines = new List<LyricLine>();
        foreach (XmlElement p in xml.GetElementsByTagName("p"))
        {
            var sb = new StringBuilder();
            double? start = ParseTtmlTime(p.GetAttribute("begin"));
            foreach (XmlNode child in p.ChildNodes)
            {
                if (child is XmlElement span)
                {
                    if (span.GetAttribute("role", "http://www.w3.org/ns/ttml#metadata") == "x-bg" || span.GetAttribute("ttm:role") == "x-bg") continue;
                    start ??= ParseTtmlTime(span.GetAttribute("begin"));
                    sb.Append(span.InnerText);
                }
                else if (child is XmlText or XmlWhitespace or XmlSignificantWhitespace) sb.Append(child.Value);
            }
            if (start != null) lines.Add(new LyricLine(TimeSpan.FromMilliseconds(start.Value), Regex.Replace(sb.ToString(), @"\s+", " ").Trim()));
        }
        lines.Sort((a, b) => a.Time.CompareTo(b.Time));
        return lines.Count > 0 ? new Found("Better Lyrics", duration.TotalSeconds, lines) : null;
    }

    /// <summary>TTML-Zeit ("1:02.345", "62.345", "0:01:02.3", "62s") in Millisekunden.</summary>
    internal static double? ParseTtmlTime(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (s.EndsWith('s') && double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var secs)) return secs * 1000;
        var parts = s.Split(':');
        double total = 0;
        foreach (var part in parts)
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
            total = total * 60 + v;
        }
        return total * 1000;
    }
}
