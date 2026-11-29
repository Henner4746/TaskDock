using System.Text;
using System.Text.Json;

namespace TaskDock.Services;

public enum ClaudeState { None, Working, Waiting, Done, Stopped }

public sealed class ClaudeStatus
{
    public ClaudeState State { get; set; }
    public string Activity { get; set; } = "";
    public string Project { get; set; } = "";
    public string? Title { get; set; }
    public string? PlanStep { get; set; }
    public DateTimeOffset? TurnStart { get; set; }
    public DateTimeOffset LastEvent { get; set; }
    public int OtherActiveSessions { get; set; }
}

/// <summary>
/// Liest, was Claude Code gerade tut. Claude Code schreibt jede Sitzung laufend als JSONL-Datei
/// nach %USERPROFILE%\.claude\projects\…; hier wird nur das Ende der neuesten Datei gelesen.
/// Es wird nichts verändert und nichts verschickt.
/// </summary>
internal static class ClaudeActivity
{
    public static readonly TimeSpan ActiveWindow = TimeSpan.FromMinutes(30);
    private const int TailBytes = 2_000_000;

    private static string ProjectsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");

    /// <summary>Sitzungsdateien, die in den letzten 30 Minuten geschrieben wurden (neueste zuerst).</summary>
    public static List<FileInfo> FindRecentSessions()
    {
        var list = new List<FileInfo>();
        try
        {
            var root = new DirectoryInfo(ProjectsDir);
            if (!root.Exists) return list;
            var cutoff = DateTime.Now - ActiveWindow;
            foreach (var dir in root.EnumerateDirectories())
                foreach (var f in dir.EnumerateFiles("*.jsonl"))
                    if (f.LastWriteTime >= cutoff) list.Add(f);
        }
        catch (Exception ex) { Log.Error("Claude-Sitzungen suchen", ex); }
        return list.OrderByDescending(f => f.LastWriteTime).ToList();
    }

    private sealed class Event
    {
        public string Kind = "";   // tool_use | text | thinking | tool_result | prompt | meta | interrupt
        public string? Stop;
        public string? Tool;
        public JsonElement Input;
        public DateTimeOffset Time;
    }

    public static ClaudeStatus? Parse(string path)
    {
        List<string> lines;
        try { lines = ReadTailLines(path); }
        catch (Exception ex) { Log.Error("Claude-Verlauf lesen", ex); return null; }

        Event? last = null;
        DateTimeOffset? turnStart = null;
        string? title = null, cwd = null;
        var planCalls = new List<JsonElement>(); // in zeitlicher Reihenfolge
        bool planClosed = false, planFound = false;

        // Werkzeuge der letzten Claude-Nachricht und alle schon gemeldeten Ergebnisse:
        // ein Aufruf ohne Ergebnis ist der, der gerade läuft.
        string? lastMessageId = null;
        var messageTools = new List<(string Id, string Name, JsonElement Input)>();
        var resultIds = new HashSet<string>(StringComparer.Ordinal);

        for (int i = lines.Count - 1, seen = 0; i >= 0 && seen < 4000; i--, seen++)
        {
            var line = lines[i];
            if (line.Length < 2 || line.Length > 400_000) continue;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(line); }
            catch { continue; } // z. B. die gerade geschriebene, noch unvollständige Zeile

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                var type = Str(root, "type");
                if (type == "custom-title")
                {
                    title ??= Str(root, "customTitle");
                    continue;
                }
                if (type is not ("assistant" or "user")) continue;
                if (IsTrue(root, "isSidechain")) continue; // Unteragenten
                if (!root.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object) continue;

                cwd ??= Str(root, "cwd");
                var ev = ToEvent(type, msg, IsTrue(root, "isMeta"), Date(root, "timestamp") ?? DateTimeOffset.MinValue);
                if (ev == null) continue;
                last ??= ev;
                if (turnStart == null && ev.Kind == "prompt") turnStart = ev.Time;

                if (msg.TryGetProperty("content", out var blocksAll) && blocksAll.ValueKind == JsonValueKind.Array)
                {
                    if (type == "user")
                    {
                        foreach (var c in blocksAll.EnumerateArray())
                            if (Str(c, "type") == "tool_result" && Str(c, "tool_use_id") is { } rid) resultIds.Add(rid);
                    }
                    else
                    {
                        var messageId = Str(msg, "id");
                        lastMessageId ??= messageId;
                        if (messageId != null && messageId == lastMessageId)
                        {
                            var tools = new List<(string, string, JsonElement)>();
                            foreach (var c in blocksAll.EnumerateArray())
                            {
                                if (Str(c, "type") == "tool_use" && Str(c, "id") is { } tid)
                                    tools.Add((tid, Str(c, "name") ?? "", c.TryGetProperty("input", out var ti) ? ti.Clone() : default));
                            }
                            messageTools.InsertRange(0, tools);
                        }
                    }
                }

                // Aufgabenliste (update_plan / TodoWrite) rückwärts einsammeln
                if (!planFound && type == "assistant" && msg.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
                {
                    var blocks = content.EnumerateArray().Reverse().ToList();
                    foreach (var c in blocks)
                    {
                        if (Str(c, "type") != "tool_use") continue;
                        var name = Str(c, "name") ?? "";
                        if (name.EndsWith("wrap_up", StringComparison.Ordinal) && planCalls.Count == 0)
                        {
                            planClosed = true; // nach der letzten Liste wurde die Aufgabe abgeschlossen
                            planFound = true;
                            break;
                        }
                        if ((name.EndsWith("update_plan", StringComparison.Ordinal) || name == "TodoWrite")
                            && c.TryGetProperty("input", out var input) && input.ValueKind == JsonValueKind.Object)
                        {
                            planCalls.Insert(0, input.Clone());
                            if (input.TryGetProperty("items", out _) || input.TryGetProperty("todos", out _))
                            {
                                planFound = true;
                                break;
                            }
                        }
                    }
                }

                if (last != null && turnStart != null && planFound) break;
            }
        }

        if (last == null) return null;

        var status = new ClaudeStatus
        {
            Title = title,
            Project = cwd != null ? Path.GetFileName(cwd.TrimEnd('\\', '/')) : "",
            TurnStart = turnStart,
            LastEvent = last.Time,
            PlanStep = planClosed ? null : PlanStep(planCalls),
        };

        if (last.Kind is "tool_use" or "tool_result")
        {
            // Werkzeuge laufen nacheinander: das erste ohne Ergebnis ist das aktuelle
            var running = messageTools.FirstOrDefault(t => !resultIds.Contains(t.Id));
            if (running.Id != null) ClassifyTool(status, running.Name, running.Input);
            else
            {
                status.State = ClaudeState.Working;
                status.Activity = "Denkt nach …";
            }
            return status;
        }

        switch (last.Kind)
        {
            case "text":
                if (last.Stop is "end_turn" or "stop_sequence")
                {
                    status.State = ClaudeState.Done;
                    status.Activity = "Wartet auf deine nächste Nachricht";
                }
                else
                {
                    status.State = ClaudeState.Working;
                    status.Activity = "Schreibt …";
                }
                break;
            case "interrupt":
                status.State = ClaudeState.Stopped;
                status.Activity = "Von dir abgebrochen";
                break;
            case "prompt":
                status.State = ClaudeState.Working;
                status.Activity = "Liest deine Nachricht …";
                break;
            default: // thinking, meta
                status.State = ClaudeState.Working;
                status.Activity = "Denkt nach …";
                break;
        }
        return status;
    }

    private static void ClassifyTool(ClaudeStatus status, string tool, JsonElement input)
    {
        if (tool == "AskUserQuestion")
        {
            status.State = ClaudeState.Waiting;
            status.Activity = "Hat dir eine Frage gestellt";
        }
        else if (tool == "ExitPlanMode")
        {
            status.State = ClaudeState.Waiting;
            status.Activity = "Wartet auf Freigabe des Plans";
        }
        else if (tool.EndsWith("wrap_up", StringComparison.Ordinal))
        {
            status.State = ClaudeState.Done;
            status.Activity = "Fasst zusammen";
        }
        else
        {
            status.State = ClaudeState.Working;
            status.Activity = Describe(tool, input);
        }
    }

    private static Event? ToEvent(string type, JsonElement msg, bool isMeta, DateTimeOffset time)
    {
        var ev = new Event { Time = time, Stop = Str(msg, "stop_reason") };
        if (!msg.TryGetProperty("content", out var content)) return null;

        if (content.ValueKind == JsonValueKind.String)
        {
            var s = content.GetString() ?? "";
            ev.Kind = type == "user" ? (isMeta ? "meta" : IsInterrupt(s) ? "interrupt" : "prompt") : "text";
            return ev;
        }
        if (content.ValueKind != JsonValueKind.Array) return null;

        JsonElement? lastItem = null;
        bool hasToolResult = false;
        foreach (var c in content.EnumerateArray())
        {
            lastItem = c;
            if (Str(c, "type") == "tool_result") hasToolResult = true;
        }
        if (lastItem is not { } item) return null;

        if (type == "user")
        {
            if (hasToolResult) ev.Kind = "tool_result";
            else if (isMeta) ev.Kind = "meta";
            else ev.Kind = IsInterrupt(Str(item, "text") ?? "") ? "interrupt" : "prompt";
            return ev;
        }

        ev.Kind = Str(item, "type") ?? "";
        if (ev.Kind == "tool_use")
        {
            ev.Tool = Str(item, "name");
            if (item.TryGetProperty("input", out var input)) ev.Input = input.Clone();
        }
        return ev;
    }

    private static string? PlanStep(List<JsonElement> calls)
    {
        List<(string Text, string Status)>? items = null;
        foreach (var input in calls)
        {
            if ((input.TryGetProperty("items", out var arr) || input.TryGetProperty("todos", out arr)) && arr.ValueKind == JsonValueKind.Array)
            {
                items = arr.EnumerateArray()
                    .Select(it => (Str(it, "activeForm") ?? Str(it, "content") ?? "", Str(it, "status") ?? "pending"))
                    .ToList();
                continue;
            }
            if (items == null) continue;

            if (IsTrue(input, "advance"))
            {
                int cur = items.FindIndex(x => x.Status == "in_progress");
                if (cur >= 0) items[cur] = (items[cur].Text, "completed");
                int next = items.FindIndex(x => x.Status == "pending");
                if (next >= 0) items[next] = (items[next].Text, "in_progress");
            }
            if (input.TryGetProperty("done", out var done) && done.ValueKind == JsonValueKind.Array)
            {
                foreach (var d in done.EnumerateArray())
                    if (d.ValueKind == JsonValueKind.Number && d.TryGetInt32(out int n) && n >= 1 && n <= items.Count)
                        items[n - 1] = (items[n - 1].Text, "completed");
            }
            if (input.TryGetProperty("start", out var start) && start.ValueKind == JsonValueKind.Number
                && start.TryGetInt32(out int s) && s >= 1 && s <= items.Count)
            {
                items[s - 1] = (items[s - 1].Text, "in_progress");
            }
        }
        if (items == null || items.Count == 0) return null;
        int idx = items.FindIndex(x => x.Status == "in_progress");
        return idx < 0 ? null : $"Schritt {idx + 1}/{items.Count}: {items[idx].Text}";
    }

    private static string Describe(string tool, JsonElement input)
    {
        var file = FileName(Str(input, "file_path") ?? Str(input, "notebook_path"));
        var desc = Str(input, "description");
        switch (tool)
        {
            case "Edit":
            case "MultiEdit":
            case "NotebookEdit":
                return file != null ? $"Bearbeitet {file}" : "Bearbeitet eine Datei";
            case "Write": return file != null ? $"Schreibt {file}" : "Schreibt eine Datei";
            case "Read": return file != null ? $"Liest {file}" : "Liest eine Datei";
            case "Bash":
            case "PowerShell":
                return string.IsNullOrWhiteSpace(desc) ? "Führt einen Befehl aus" : desc!;
            case "Grep": return "Durchsucht den Code";
            case "Glob": return "Sucht Dateien";
            case "WebSearch": return Str(input, "query") is { } q ? $"Sucht im Web: {q}" : "Sucht im Web";
            case "WebFetch": return "Liest eine Webseite";
            case "Agent":
            case "Task":
                return desc != null ? $"Helfer: {desc}" : "Startet einen Helfer";
            case "Skill": return "Lädt eine Anleitung";
            case "ToolSearch": return "Lädt Werkzeuge";
            case "TodoWrite": return "Plant die nächsten Schritte";
            case "SendUserFile": return "Schickt dir eine Datei";
            case "Artifact": return "Erstellt eine Seite";
        }
        if (tool.EndsWith("update_plan", StringComparison.Ordinal)) return "Aktualisiert den Plan";
        if (tool.Contains("Claude_Browser") || tool.Contains("claude-in-chrome")) return "Benutzt den Browser";
        if (tool.Contains("computer-use")) return "Steuert den Computer";
        if (tool.StartsWith("mcp__", StringComparison.Ordinal))
            return "Nutzt " + tool.Split("__")[^1].Replace('_', ' ');
        return $"Nutzt {tool}";
    }

    private static List<string> ReadTailLines(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long start = Math.Max(0, fs.Length - TailBytes);
        fs.Seek(start, SeekOrigin.Begin);
        var buffer = new byte[fs.Length - start];
        int read = 0;
        while (read < buffer.Length)
        {
            int n = fs.Read(buffer, read, buffer.Length - read);
            if (n <= 0) break;
            read += n;
        }
        var lines = Encoding.UTF8.GetString(buffer, 0, read).Split('\n').ToList();
        if (start > 0 && lines.Count > 0) lines.RemoveAt(0); // erste Zeile ist angeschnitten
        return lines;
    }

    private static bool IsInterrupt(string s) => s.StartsWith("[Request interrupted", StringComparison.Ordinal);

    private static string? FileName(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : Path.GetFileName(path.TrimEnd('\\', '/'));

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool IsTrue(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static DateTimeOffset? Date(JsonElement e, string name) =>
        Str(e, name) is { } s && DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
}
