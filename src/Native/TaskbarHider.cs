using System.Globalization;
using TaskDock.Services;

namespace TaskDock.Native;

/// <summary>
/// Blendet die Windows-Taskleiste aus, solange das Dock läuft, und stellt sie danach wieder her.
/// Windows-Dateien werden nicht verändert: Die Taskleiste wird auf "automatisch ausblenden"
/// gestellt (damit sie keinen Platz mehr reserviert) und ihr Fenster versteckt.
/// Der ursprüngliche Zustand wird in einer Datei gemerkt, damit er auch nach einem Absturz
/// beim nächsten Start (oder mit "TaskDock.exe --restore") zurückkommt.
/// </summary>
internal sealed class TaskbarHider
{
    private const uint ABS_AUTOHIDE = 0x1;

    private static string StateFile => Path.Combine(AppPaths.DataDir, "taskbar-state.txt");

    private uint _original;

    public bool IsActive { get; private set; }

    /// <summary>Auch die Taskleisten der weiteren Bildschirme verstecken (wenn dort ein eigenes Dock läuft).</summary>
    public bool IncludeSecondary
    {
        get => _includeSecondary;
        set
        {
            if (_includeSecondary == value) return;
            _includeSecondary = value;
            if (!IsActive) return;
            if (value) HideTrayWindow();
            else ShowSecondary();
        }
    }
    private bool _includeSecondary;

    public void Hide()
    {
        try
        {
            if (!IsActive)
            {
                _original = ReadSavedState() ?? AppBar.GetTaskbarState();
                File.WriteAllText(StateFile, _original.ToString(CultureInfo.InvariantCulture));
                IsActive = true;
                Log.Write($"Windows-Taskleiste wird ausgeblendet (ursprünglicher Zustand {_original})");
            }
            if ((AppBar.GetTaskbarState() & ABS_AUTOHIDE) == 0)
                AppBar.SetTaskbarState(_original | ABS_AUTOHIDE);
            HideTrayWindow();
        }
        catch (Exception ex) { Log.Error("Taskleiste ausblenden", ex); }
    }

    /// <summary>Versteckt die Taskleiste erneut, falls Windows sie wieder eingeblendet hat.</summary>
    public void Reapply()
    {
        if (IsActive) HideTrayWindow();
    }

    public void OnWindowShown(IntPtr hwnd)
    {
        if (!IsActive) return;
        if (hwnd == Win32.FindExplorerTray()
            || (_includeSecondary && Win32.GetClassName(hwnd) == "Shell_SecondaryTrayWnd"))
            Win32.ShowWindow(hwnd, Win32.SW_HIDE);
    }

    public void Restore()
    {
        if (!IsActive) return;
        IsActive = false;
        RestoreCore(_original);
        Log.Write("Windows-Taskleiste wiederhergestellt");
    }

    private static void ShowSecondary()
    {
        foreach (var h in Win32.GetSecondaryTaskbars())
            if (!Win32.IsWindowVisible(h)) Win32.ShowWindow(h, Win32.SW_SHOWNA);
    }

    /// <summary>Stellt einen Zustand wieder her, der von einem früheren (abgestürzten) Lauf übrig ist.</summary>
    public static void RestoreLeftover()
    {
        var saved = ReadSavedState();
        if (saved is uint state)
        {
            RestoreCore(state);
            Log.Write("Übrig gebliebener Taskleisten-Zustand wiederhergestellt");
        }
        else
        {
            var tray = Win32.FindExplorerTray();
            if (tray != IntPtr.Zero && !Win32.IsWindowVisible(tray)) Win32.ShowWindow(tray, Win32.SW_SHOWNA);
        }
    }

    private void HideTrayWindow()
    {
        var tray = Win32.FindExplorerTray();
        if (tray != IntPtr.Zero && Win32.IsWindowVisible(tray)) Win32.ShowWindow(tray, Win32.SW_HIDE);
        if (_includeSecondary)
            foreach (var h in Win32.GetSecondaryTaskbars())
                if (Win32.IsWindowVisible(h)) Win32.ShowWindow(h, Win32.SW_HIDE);
    }

    private static void RestoreCore(uint state)
    {
        try { AppBar.SetTaskbarState(state); } catch (Exception ex) { Log.Error("Taskleisten-Zustand", ex); }
        var tray = Win32.FindExplorerTray();
        if (tray != IntPtr.Zero) Win32.ShowWindow(tray, Win32.SW_SHOWNA);
        ShowSecondary();
        try { File.Delete(StateFile); } catch { }
    }

    private static uint? ReadSavedState()
    {
        try
        {
            if (File.Exists(StateFile) &&
                uint.TryParse(File.ReadAllText(StateFile).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                return v;
        }
        catch { }
        return null;
    }
}
