using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TaskDock.Services;

public sealed record LyricLine(TimeSpan Time, string Text);

/// <summary>
/// Synchronisierte Songtexte von LRCLIB (lrclib.net, kostenlos, ohne Konto).
/// Dafür werden Titel, Interpret, Album und Länge des Songs an lrclib.net geschickt.
/// </summary>
internal static class LyricsService
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly Dictionary<string, List<LyricLine>?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Regex TimeTag = new(@"\[(\d{1,3}):(\d{1,2}(?:[.:]\d{1,3})?)\]", RegexOptions.Compiled);
    private static readonly Regex OffsetTag = new(@"\[offset:\s*([+-]?\d+)\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TaskDock/0.3 (Windows desktop dock)");
        return client;
    }

    /// <summary>Alle gefundenen Fassungen eines Songs – die passende wird bei jeder Anfrage nach der Länge gewählt.</summary>
    private sealed class Entry
    {
        public readonly List<Candidate> All = new();
        public bool Searched;
        public int ExactFor = -1; // Länge (s), für die schon genau nachgefragt wurde
        public bool ExtraDone;
    }

    private static readonly Dictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);

    public static async Task<List<LyricLine>?> GetAsync(string title, string artist, string album, TimeSpan duration)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var key = artist + "|" + title;
        if (!Entries.TryGetValue(key, out var entry)) Entries[key] = entry = new Entry();
        int seconds = (int)Math.Round(duration.TotalSeconds);

        try
        {
            // 1) Genauer Treffer über Titel, Interpret, Album und Länge – sobald die Länge bekannt ist
            if (!string.IsNullOrWhiteSpace(album) && seconds > 5 && Math.Abs(entry.ExactFor - seconds) > 2)
            {
                entry.ExactFor = seconds;
                var url = "https://lrclib.net/api/get?track_name=" + E(title) + "&artist_name=" + E(artist)
                          + "&album_name=" + E(album) + "&duration=" + seconds.ToString(CultureInfo.InvariantCulture);
                using var resp = await Http.GetAsync(url);
                if (resp.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                    if (ToCandidate(doc.RootElement) is { } c && entry.All.All(o => o.Id != c.Id)) entry.All.Add(c);
                }
            }
            // 2) Suche – liefert weitere Versionen zum Vergleich (auch ohne Zusätze wie "(feat. …)")
            if (!entry.Searched)
            {
                foreach (var t in new[] { title, CleanTitle(title) }.Distinct())
                {
                    await SearchAsync(t, artist, entry.All);
                    if (entry.All.Count >= 3) break;
                }
                entry.Searched = true;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Songtext laden", ex);
            if (entry.All.Count == 0)
            {
                Entries.Remove(key); // nichts gefunden wegen Fehler → später neu versuchen
                return null;
            }
        }

        // 3) Keine eindeutige Fassung bei LRCLIB → weitere Quellen fragen (einmal pro Song, sobald die Länge bekannt ist)
        if (ExtraSources && !entry.ExtraDone && (seconds > 5 || entry.All.Count == 0) && !IsConfirmed(entry.All, duration))
        {
            entry.ExtraDone = true;
            foreach (var f in await LyricsSources.SearchAllAsync(title, artist, album, duration))
            {
                var first = f.Lines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.Text));
                if (first == null) continue;
                entry.All.Add(new Candidate(-(entry.All.Count + 1000), f.Duration, f.Lines, first.Time.TotalSeconds, f.Source));
            }
        }

        return Choose(entry.All, duration);
    }

    /// <summary>Weitere Quellen (LyricsPlus, NetEase, Kugou, SyncLRC, Better Lyrics) mitfragen – Einstellung.</summary>
    public static bool ExtraSources { get; set; } = true;

    /// <summary>Gibt es eine Fassung passender Länge, deren Timing eine zweite bestätigt?</summary>
    private static bool IsConfirmed(List<Candidate> all, TimeSpan duration)
    {
        double target = duration.TotalSeconds;
        var pool = target > 5 ? all.Where(c => c.Duration <= 0 || Math.Abs(c.Duration - target) <= 12).ToList() : all;
        return pool.Any(c => all.Any(o => !ReferenceEquals(o, c) && Agree(o, c)));
    }

    private static readonly Regex NonWord = new(@"[^\p{L}\p{N}]+", RegexOptions.Compiled);

    /// <summary>
    /// Bestätigen sich zwei Fassungen? Gleiche Zeilen (gleicher Text) müssen im Mittel weniger als 0,8 s
    /// auseinanderliegen. Vergleicht den ganzen Song – ein vorangestelltes "One, two …" oder eine Titelzeile stört nicht.
    /// </summary>
    private static bool Agree(Candidate a, Candidate b)
    {
        var index = new Dictionary<string, List<double>>();
        foreach (var l in b.Lines)
        {
            var key = NonWord.Replace(l.Text.ToLowerInvariant(), "");
            if (key.Length < 4) continue;
            if (!index.TryGetValue(key, out var list)) index[key] = list = new List<double>();
            list.Add(l.Time.TotalSeconds);
        }
        var diffs = new List<double>();
        foreach (var l in a.Lines)
        {
            var key = NonWord.Replace(l.Text.ToLowerInvariant(), "");
            if (key.Length < 4 || !index.TryGetValue(key, out var times)) continue;
            double t = l.Time.TotalSeconds;
            diffs.Add(times.Select(x => x - t).OrderBy(Math.Abs).First()); // gleiche Zeile, die zeitlich am nächsten liegt
        }
        if (diffs.Count < 4) return false;
        diffs.Sort();
        return Math.Abs(diffs[diffs.Count / 2]) <= 0.8;
    }

    private sealed record Candidate(long Id, double Duration, List<LyricLine> Lines, double FirstLine, string Source = "LRCLIB");

    /// <summary>
    /// Wählt die Version, deren Timing die meisten anderen bestätigen. Einzelne Einträge in LRCLIB
    /// sind manchmal um viele Sekunden verschoben – die Mehrheit liegt fast immer richtig.
    /// </summary>
    private static List<LyricLine>? Choose(List<Candidate> all, TimeSpan duration)
    {
        if (all.Count == 0) return null;
        double target = duration.TotalSeconds;
        var pool = target > 5 ? all.Where(c => c.Duration <= 0 || Math.Abs(c.Duration - target) <= 12).ToList() : all;
        if (pool.Count == 0) pool = all;

        var best = pool
            .Select(c => (c, Votes: all.Count(o => ReferenceEquals(o, c) || Agree(o, c))))
            .OrderByDescending(x => x.Votes)
            .ThenBy(x => target > 5 && x.c.Duration > 0 ? Math.Abs(x.c.Duration - target) : 0)
            .First();
        Log.Write($"Songtext: {all.Count} Versionen, gewählt {best.c.Source} {best.c.Duration:0.#} s (erste Zeile {best.c.FirstLine:0.0} s, {best.Votes} Stimmen)");
        return best.c.Lines;
    }

    private static async Task SearchAsync(string title, string artist, List<Candidate> into)
    {
        var url = "https://lrclib.net/api/search?track_name=" + E(title) + (string.IsNullOrWhiteSpace(artist) ? "" : "&artist_name=" + E(artist));
        using var resp = await Http.GetAsync(url);
        if (!resp.IsSuccessStatusCode) return;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return;
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (ToCandidate(item) is { } c && into.All(o => o.Id != c.Id)) into.Add(c);
            if (into.Count >= 25) break;
        }
    }

    private static Candidate? ToCandidate(JsonElement e)
    {
        if (!e.TryGetProperty("syncedLyrics", out var s) || s.ValueKind != JsonValueKind.String) return null;
        var lines = ParseLrc(s.GetString() ?? "");
        var first = lines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.Text));
        if (first == null) return null;
        long id = e.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.Number ? i.GetInt64() : -lines.Count;
        double dur = e.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0;
        return new Candidate(id, dur, lines, first.Time.TotalSeconds);
    }

    public static List<LyricLine> ParseLrc(string lrc)
    {
        var result = new List<LyricLine>();
        double offset = 0;
        var off = OffsetTag.Match(lrc);
        if (off.Success) offset = int.Parse(off.Groups[1].Value, CultureInfo.InvariantCulture) / 1000.0;

        foreach (var raw in lrc.Split('\n'))
        {
            var line = raw.Trim();
            var matches = TimeTag.Matches(line);
            if (matches.Count == 0) continue;
            var text = TimeTag.Replace(line, "").Trim();
            foreach (Match m in matches)
            {
                double min = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                double sec = double.Parse(m.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture);
                var time = TimeSpan.FromSeconds(Math.Max(0, min * 60 + sec - offset));
                result.Add(new LyricLine(time, text));
            }
        }
        result.Sort((a, b) => a.Time.CompareTo(b.Time));
        return result;
    }

    private static string CleanTitle(string title)
    {
        var t = Regex.Replace(title, @"\s*[\(\[].*?[\)\]]", "");
        t = Regex.Replace(t, @"\s+-\s+.*$", "");
        return t.Trim();
    }

    private static string E(string s) => Uri.EscapeDataString(s.Trim());
}
