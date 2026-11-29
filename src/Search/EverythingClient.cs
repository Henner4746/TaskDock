using System.Runtime.InteropServices;
using System.Windows.Interop;
using TaskDock.Native;
using TaskDock.Services;

namespace TaskDock.Search;

/// <summary>
/// Dateisuche über "Everything" von voidtools (muss installiert sein und laufen). Spricht Everything direkt
/// über seine Fenster-Schnittstelle an (IPC per WM_COPYDATA, wie das offizielle SDK) – keine Zusatz-DLL nötig.
/// </summary>
internal sealed class EverythingClient : IDisposable
{
    private const int WM_COPYDATA = 0x004A;
    private const int COPYDATA_QUERY2W = 18;
    private const uint REQUEST_FULL_PATH_AND_NAME = 0x4;
    private const uint SORT_DATE_MODIFIED_DESCENDING = 14;
    private const uint ITEM_FOLDER = 0x1;
    private const int ReplyId = 0x54446F63; // eigene Kennung für die Antwort

    public sealed record Item(string Path, bool IsFolder);

    private readonly HwndSource _window;
    private TaskCompletionSource<List<Item>>? _pending;

    public EverythingClient()
    {
        // Unsichtbares Nachrichtenfenster, an das Everything die Treffer schickt
        _window = new HwndSource(new HwndSourceParameters("TaskDock-Everything") { ParentWindow = new IntPtr(-3) /*HWND_MESSAGE*/, Width = 0, Height = 0 });
        _window.AddHook(WndProc);
    }

    /// <summary>Läuft Everything gerade?</summary>
    public static bool IsAvailable => FindEverything() != IntPtr.Zero;

    /// <summary>Ist Everything installiert (auch wenn es gerade nicht läuft)?</summary>
    public static string? InstalledPath
    {
        get
        {
            foreach (var dir in new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            })
            {
                var exe = Path.Combine(dir, "Everything", "Everything.exe");
                if (File.Exists(exe)) return exe;
            }
            return null;
        }
    }

    private static IntPtr FindEverything() => Win32.FindWindow("EVERYTHING_TASKBAR_NOTIFICATION", null);

    /// <summary>Sucht Dateien und Ordner (höchstens 1,5 s warten). Leere Liste, wenn Everything nicht läuft.</summary>
    public async Task<List<Item>> SearchAsync(string query, int max = 6)
    {
        var everything = FindEverything();
        if (everything == IntPtr.Zero || string.IsNullOrWhiteSpace(query)) return new();
        _pending?.TrySetCanceled();
        var tcs = new TaskCompletionSource<List<Item>>();
        _pending = tcs;

        // EVERYTHING_IPC_QUERY2: 7 × DWORD, danach der Suchtext (UTF-16, mit Null am Ende)
        var text = query.Trim() + "\0";
        int size = 7 * 4 + text.Length * 2;
        IntPtr buffer = Marshal.AllocHGlobal(size);
        IntPtr cds = Marshal.AllocHGlobal(Marshal.SizeOf<COPYDATASTRUCT>());
        try
        {
            Marshal.WriteInt32(buffer, 0, (int)_window.Handle.ToInt64());
            Marshal.WriteInt32(buffer, 4, ReplyId);
            Marshal.WriteInt32(buffer, 8, 0);                      // Suchoptionen: keine
            Marshal.WriteInt32(buffer, 12, 0);                     // ab Treffer 0
            Marshal.WriteInt32(buffer, 16, max);                   // höchstens so viele
            Marshal.WriteInt32(buffer, 20, (int)REQUEST_FULL_PATH_AND_NAME);
            Marshal.WriteInt32(buffer, 24, (int)SORT_DATE_MODIFIED_DESCENDING);
            var chars = text.ToCharArray();
            Marshal.Copy(chars, 0, buffer + 28, chars.Length);
            Marshal.StructureToPtr(new COPYDATASTRUCT { dwData = new IntPtr(COPYDATA_QUERY2W), cbData = size, lpData = buffer }, cds, false);
            var ok = Win32.SendMessageTimeout(everything, WM_COPYDATA, _window.Handle, cds, Win32.SMTO_ABORTIFHUNG, 1000, out var result);
            if (ok == IntPtr.Zero || result == IntPtr.Zero) return new();
        }
        finally
        {
            Marshal.FreeHGlobal(cds);
            Marshal.FreeHGlobal(buffer);
        }

        var done = await Task.WhenAny(tcs.Task, Task.Delay(1500));
        return done == tcs.Task && tcs.Task.IsCompletedSuccessfully ? tcs.Task.Result : new();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_COPYDATA || lParam == IntPtr.Zero) return IntPtr.Zero;
        var cds = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
        if (cds.dwData != new IntPtr(ReplyId)) return IntPtr.Zero;
        handled = true;
        try { _pending?.TrySetResult(Parse(cds.lpData, cds.cbData)); }
        catch (Exception ex)
        {
            Log.Error("Everything-Antwort", ex);
            _pending?.TrySetResult(new());
        }
        return new IntPtr(1);
    }

    /// <summary>EVERYTHING_IPC_LIST2 lesen: Kopf (5 × DWORD), dann je Treffer (Flags, Datenposition).</summary>
    private static List<Item> Parse(IntPtr data, int size)
    {
        var list = new List<Item>();
        if (data == IntPtr.Zero || size < 20) return list;
        int count = Marshal.ReadInt32(data, 4);
        for (int i = 0; i < count; i++)
        {
            int itemPos = 20 + i * 8;
            if (itemPos + 8 > size) break;
            uint flags = (uint)Marshal.ReadInt32(data, itemPos);
            int offset = Marshal.ReadInt32(data, itemPos + 4);
            if (offset <= 0 || offset + 4 > size) continue;
            int len = Marshal.ReadInt32(data, offset);
            if (len <= 0 || offset + 4 + len * 2 > size) continue;
            var path = Marshal.PtrToStringUni(data + offset + 4, len);
            list.Add(new Item(path, (flags & ITEM_FOLDER) != 0));
        }
        return list;
    }

    public void Dispose() => _window.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }
}
