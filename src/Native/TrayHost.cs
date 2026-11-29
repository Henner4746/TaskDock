using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TaskDock.Services;

namespace TaskDock.Native;

/// <summary>Ein Symbol im Infobereich (z. B. Discord, Steam, OneDrive).</summary>
public sealed class TrayIcon
{
    public IntPtr HWnd { get; init; }
    public uint UID { get; init; }
    public Guid Guid { get; init; }
    public string Key { get; init; } = "";
    public uint CallbackMessage { get; set; }
    public uint Version { get; set; }
    public string Tip { get; set; } = "";
    public ImageSource? Icon { get; set; }
    public bool Hidden { get; set; }
    public uint ProcessId { get; set; }
}

/// <summary>
/// Empfängt die Infobereich-Symbole aller Programme. Unter Windows 11 lassen sie sich nicht aus der
/// Explorer-Taskleiste auslesen – darum meldet sich TaskDock (wie RetroBar/ManagedShell) mit einem eigenen,
/// unsichtbaren Fenster der Klasse "Shell_TrayWnd" an und bittet alle Programme, ihre Symbole neu zu melden.
/// Jede Nachricht wird unverändert an die echte Explorer-Taskleiste weitergereicht, damit dort alles
/// (Symbole, AppBars, Benachrichtigungen) weiter funktioniert. Läuft auf einem eigenen Thread, damit
/// andere Programme nie auf die Oberfläche von TaskDock warten müssen.
/// </summary>
internal sealed class TrayHost : IDisposable
{
    private const int WM_COPYDATA = 0x004A, WM_DESTROY = 0x0002, WM_CLOSE = 0x0010, WM_USER = 0x0400, WM_COMMAND = 0x0111;
    private const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const uint NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_STATE = 0x8, NIF_GUID = 0x20;
    private const uint NIS_HIDDEN = 0x1;
    private const int TrayMagic = 0x34753423;

    /// <summary>Unsere eigene "TaskbarCreated"-Meldung soll das Dock nicht für einen Explorer-Neustart halten.</summary>
    public static DateTime IgnoreTaskbarCreatedUntil { get; private set; }

    private readonly Dispatcher _ui;
    private readonly Dictionary<string, TrayIcon> _icons = new(); // nur auf dem UI-Thread benutzen
    private readonly List<string> _order = new();
    private Thread? _thread;
    private IntPtr _hwnd;
    private WndProcDelegate? _proc; // muss leben, solange das Fenster existiert
    private readonly ManualResetEventSlim _ready = new();

    public event Action? Changed;

    public TrayHost(Dispatcher ui) => _ui = ui;

    public IReadOnlyList<TrayIcon> Icons => _order.Select(k => _icons[k]).Where(i => !i.Hidden && i.Icon != null).ToList();
    public bool IsRunning => _hwnd != IntPtr.Zero;

    /// <summary>Für das Protokoll: Programmnamen aller gemeldeten Symbole (auch versteckte/ohne Bild).</summary>
    public string Describe() => string.Join(", ", _order.Select(k => _icons[k]).Select(i =>
    {
        string name;
        try { name = System.Diagnostics.Process.GetProcessById((int)i.ProcessId).ProcessName; }
        catch { name = "?"; }
        return name + (i.Hidden ? "[versteckt]" : "") + (i.Icon == null ? "[ohne Bild]" : "");
    }));

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "TaskDock-Infobereich" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait(3000);
        if (_hwnd == IntPtr.Zero) return;

        KeepFirst();
        // Alle Programme bitten, ihre Symbole neu zu melden (so machen sie es auch nach einem Explorer-Neustart)
        IgnoreTaskbarCreatedUntil = DateTime.Now.AddSeconds(5);
        uint created = Win32.RegisterWindowMessage("TaskbarCreated");
        SendNotifyMessage(new IntPtr(0xFFFF) /*HWND_BROADCAST*/, created, IntPtr.Zero, IntPtr.Zero);
        Log.Write("Infobereich: TaskDock empfängt die Symbole");
    }

    /// <summary>Unser Fenster muss vor dem des Explorers liegen, damit Programme es zuerst finden.</summary>
    public void KeepFirst()
    {
        if (_hwnd == IntPtr.Zero) return;
        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    }

    /// <summary>Findet Windows gerade unser Fenster als Taskleiste?</summary>
    public bool IsFirst => _hwnd != IntPtr.Zero && Win32.FindWindow("Shell_TrayWnd", null) == _hwnd;

    // ------------------------------------------------------------------ Klicks an das Programm weitergeben

    private const int WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_LBUTTONDBLCLK = 0x203,
        WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205, WM_CONTEXTMENU = 0x7B, NIN_SELECT = 0x400;

    public void LeftClick(TrayIcon icon, Point screen)
    {
        Send(icon, WM_LBUTTONDOWN, screen);
        Send(icon, WM_LBUTTONUP, screen);
        if (icon.Version >= 4) Send(icon, NIN_SELECT, screen);
    }

    public void DoubleClick(TrayIcon icon, Point screen)
    {
        Send(icon, WM_LBUTTONDBLCLK, screen);
        Send(icon, WM_LBUTTONUP, screen);
    }

    public void RightClick(TrayIcon icon, Point screen)
    {
        Send(icon, WM_RBUTTONDOWN, screen);
        Send(icon, WM_RBUTTONUP, screen);
        if (icon.Version >= 4) Send(icon, WM_CONTEXTMENU, screen);
    }

    public void Hover(TrayIcon icon, Point screen) => Send(icon, WM_MOUSEMOVE, screen);

    private static void Send(TrayIcon icon, int mouseMessage, Point screen)
    {
        if (icon.CallbackMessage == 0 || !Win32.IsWindow(icon.HWnd)) return;
        AllowSetForegroundWindow(icon.ProcessId); // damit Menü/Fenster des Programms nach vorne darf
        IntPtr wParam, lParam;
        if (icon.Version >= 4)
        {
            wParam = new IntPtr(((int)screen.Y << 16) | ((int)screen.X & 0xFFFF));
            lParam = new IntPtr(((int)icon.UID << 16) | (mouseMessage & 0xFFFF));
        }
        else
        {
            wParam = new IntPtr(icon.UID);
            lParam = new IntPtr(mouseMessage);
        }
        SendNotifyMessage(icon.HWnd, icon.CallbackMessage, wParam, lParam);
    }

    // ------------------------------------------------------------------ Fenster-Thread

    private void Run()
    {
        try
        {
            _proc = WndProc;
            var wc = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
                hInstance = GetModuleHandle(null),
                lpszClassName = "Shell_TrayWnd",
            };
            if (RegisterClassEx(ref wc) == 0)
            {
                Log.Write("Infobereich: Fensterklasse nicht registriert (" + Marshal.GetLastWin32Error() + ")");
                return;
            }
            _hwnd = CreateWindowEx(0x80 /*TOOLWINDOW*/ | 0x8 /*TOPMOST*/, "Shell_TrayWnd", "", 0x80000000 /*POPUP*/,
                0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
        }
        catch (Exception ex) { Log.Error("Infobereich starten", ex); }
        finally { _ready.Set(); }
        if (_hwnd == IntPtr.Zero) return;

        while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
        UnregisterClass("Shell_TrayWnd", GetModuleHandle(null));
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == WM_COPYDATA && lParam != IntPtr.Zero)
            {
                var cds = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
                var forwarded = Forward(msg, wParam, lParam);
                if (cds.dwData == (IntPtr)1 && cds.lpData != IntPtr.Zero && cds.cbData >= 8)
                {
                    HandleNotifyIcon(cds);
                    return new IntPtr(1);
                }
                return forwarded;
            }
            if (msg == WM_DESTROY)
            {
                PostQuitMessage(0);
                return IntPtr.Zero;
            }
            if (msg == WM_CLOSE) return DefWindowProc(hwnd, msg, wParam, lParam);
            if (msg >= WM_USER || msg == WM_COMMAND) return Forward(msg, wParam, lParam);
        }
        catch (Exception ex) { Log.Error("Infobereich Nachricht", ex); }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private static IntPtr Forward(uint msg, IntPtr wParam, IntPtr lParam)
    {
        var explorer = Win32.FindExplorerTray();
        if (explorer == IntPtr.Zero) return IntPtr.Zero;
        Win32.SendMessageTimeout(explorer, msg, wParam, lParam, Win32.SMTO_ABORTIFHUNG, 3000, out var result);
        return result;
    }

    private void HandleNotifyIcon(COPYDATASTRUCT cds)
    {
        if (Marshal.ReadInt32(cds.lpData) != TrayMagic) return;
        int command = Marshal.ReadInt32(cds.lpData + 4);
        var nid = Marshal.PtrToStructure<NOTIFYICONDATA32>(cds.lpData + 8);
        var hwnd = new IntPtr((int)nid.hWnd);
        bool hasGuid = (nid.uFlags & NIF_GUID) != 0 && nid.guidItem != Guid.Empty;
        string key = hasGuid ? nid.guidItem.ToString() : $"{hwnd}:{nid.uID}";

        // Bild sofort kopieren – das Programm darf sein Symbol danach jederzeit freigeben
        ImageSource? image = null;
        if ((nid.uFlags & NIF_ICON) != 0 && nid.hIcon != 0)
        {
            try
            {
                var bmp = Imaging.CreateBitmapSourceFromHIcon(new IntPtr((int)nid.hIcon), Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bmp.Freeze();
                image = bmp;
            }
            catch { }
        }
        string? tip = (nid.uFlags & NIF_TIP) != 0 ? nid.szTip : null;
        bool? hidden = (nid.uFlags & NIF_STATE) != 0 && (nid.dwStateMask & NIS_HIDDEN) != 0 ? (nid.dwState & NIS_HIDDEN) != 0 : null;
        uint callback = (nid.uFlags & NIF_MESSAGE) != 0 ? nid.uCallbackMessage : 0;
        Win32.GetWindowThreadProcessId(hwnd, out uint pid);

        _ui.BeginInvoke(() =>
        {
            switch (command)
            {
                case NIM_ADD:
                case NIM_MODIFY:
                    if (!_icons.TryGetValue(key, out var icon))
                    {
                        // Manche Programme melden sich nach "TaskbarCreated" nur mit "ändern", weil der Explorer
                        // ihr Symbol schon kennt – dann trotzdem aufnehmen, sofern ein Bild dabei ist
                        if (command == NIM_MODIFY && image == null) return;
                        icon = new TrayIcon { HWnd = hwnd, UID = nid.uID, Guid = hasGuid ? nid.guidItem : Guid.Empty, Key = key };
                        _icons[key] = icon;
                        _order.Add(key);
                    }
                    if (image != null) icon.Icon = image;
                    if (tip != null) icon.Tip = tip;
                    if (hidden is bool h) icon.Hidden = h;
                    if (callback != 0) icon.CallbackMessage = callback;
                    if (pid != 0) icon.ProcessId = pid;
                    break;
                case NIM_DELETE:
                    if (_icons.Remove(key)) _order.Remove(key);
                    break;
                case NIM_SETVERSION:
                    if (_icons.TryGetValue(key, out var v)) v.Version = nid.uTimeoutOrVersion;
                    break;
                default:
                    return;
            }
            // Fenster verschwundener Programme aufräumen
            foreach (var dead in _icons.Values.Where(i => !Win32.IsWindow(i.HWnd)).Select(i => i.Key).ToList())
            {
                _icons.Remove(dead);
                _order.Remove(dead);
            }
            Changed?.Invoke();
        });
    }

    public void Dispose()
    {
        if (_hwnd == IntPtr.Zero) return;
        var h = _hwnd;
        _hwnd = IntPtr.Zero;
        Win32.PostMessage(h, (uint)WM_CLOSE, IntPtr.Zero, IntPtr.Zero); // DefWindowProc → DestroyWindow → Ende der Schleife
        _thread?.Join(1500);
        Log.Write("Infobereich: an den Explorer zurückgegeben");
    }

    // ------------------------------------------------------------------ Win32

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

    /// <summary>NOTIFYICONDATA, wie sie der Taskleiste geschickt wird (immer im 32-Bit-Format).</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA32
    {
        public uint cbSize;
        public uint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public uint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public uint hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool UnregisterClass(string className, IntPtr hInstance);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] private static extern bool SendNotifyMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
