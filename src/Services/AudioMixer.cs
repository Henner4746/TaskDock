using System.Diagnostics;
using System.Runtime.InteropServices;
using TaskDock.Native;

namespace TaskDock.Services;

public sealed class AudioOutput
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsDefault { get; init; }
}

/// <summary>Alle Audio-Sitzungen einer App (z. B. mehrere Browser-Tabs) zusammengefasst.</summary>
public sealed class AppAudio
{
    public string Key { get; init; } = "";
    public string Name { get; set; } = "";
    public string? ExePath { get; set; }
    public string? Aumid { get; set; }
    public bool IsSystemSounds { get; set; }
    public bool IsActive { get; set; }
    internal List<AudioMixer.Session> Sessions { get; } = new();
}

/// <summary>
/// Lautstärkemixer: Ausgabegeräte, Lautstärke pro App und Pegel – über die Windows-Core-Audio-Schnittstellen.
/// </summary>
internal static class AudioMixer
{
    // ---------------------------------------------------------------- COM-Schnittstellen

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection? devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice? device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice? device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? iface);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore? store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string? id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator? enumerator);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object? session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        // IAudioSessionControl
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string? name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string? path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
        [PreserveSig] int GetGroupingParam(out Guid param);
        [PreserveSig] int SetGroupingParam(ref Guid param, ref Guid context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
        // IAudioSessionControl2
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string? id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string? id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    /// <summary>Nicht offiziell dokumentiert, aber seit Windows 7 unverändert (u. a. von EarTrumpet genutzt).</summary>
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat();
        [PreserveSig] int GetDeviceFormat();
        [PreserveSig] int ResetDeviceFormat();
        [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod();
        [PreserveSig] int SetProcessingPeriod();
        [PreserveSig] int GetShareMode();
        [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue();
        [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
        public PROPERTYKEY(Guid f, uint p) { fmtid = f; pid = p; }
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr ptr;
    }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT pv);

    private const int eRender = 0, eMultimedia = 1, DEVICE_STATE_ACTIVE = 1, CLSCTX_ALL = 23, AudioSessionStateExpired = 2;
    private static readonly PROPERTYKEY PKEY_Device_FriendlyName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
    private static readonly Type PolicyConfigType = Type.GetTypeFromCLSID(new Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9"))!;

    internal sealed class Session
    {
        public string InstanceId = "";
        public ISimpleAudioVolume Volume = null!;
        public IAudioMeterInformation? Meter;
        public object Control = null!;

        public void Release()
        {
            try { Marshal.ReleaseComObject(Control); } catch { }
        }
    }

    // ---------------------------------------------------------------- Ausgabegeräte

    public static List<AudioOutput> GetOutputs()
    {
        var result = new List<AudioOutput>();
        var enumerator = (IMMDeviceEnumerator)CoreAudio.CreateDeviceEnumerator();
        try
        {
            string? defaultId = null;
            if (enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out var def) == 0 && def != null)
            {
                def.GetId(out defaultId);
                Marshal.ReleaseComObject(def);
            }
            if (enumerator.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, out var col) != 0 || col == null) return result;
            col.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                if (col.Item(i, out var dev) != 0 || dev == null) continue;
                try
                {
                    dev.GetId(out var id);
                    if (id == null) continue;
                    result.Add(new AudioOutput { Id = id, Name = FriendlyName(dev) ?? "Audiogerät", IsDefault = id == defaultId });
                }
                finally { Marshal.ReleaseComObject(dev); }
            }
            Marshal.ReleaseComObject(col);
        }
        catch (Exception ex) { Log.Error("Audiogeräte", ex); }
        finally { Marshal.ReleaseComObject(enumerator); }
        return result.OrderByDescending(o => o.IsDefault).ThenBy(o => o.Name).ToList();
    }

    /// <summary>Macht das Gerät zum Standard für Wiedergabe (Musik, Spiele und Anrufe).</summary>
    public static bool SetDefaultOutput(string deviceId)
    {
        object? obj = null;
        try
        {
            obj = Activator.CreateInstance(PolicyConfigType);
            if (obj is not IPolicyConfig policy) return false;
            int hr = 0;
            for (int role = 0; role < 3; role++) hr |= policy.SetDefaultEndpoint(deviceId, role);
            Log.Write($"Ausgabegerät gewechselt: 0x{hr:X8}");
            return hr == 0;
        }
        catch (Exception ex)
        {
            Log.Error("Ausgabegerät wechseln", ex);
            return false;
        }
        finally
        {
            if (obj != null) Marshal.ReleaseComObject(obj);
        }
    }

    private static string? FriendlyName(IMMDevice dev)
    {
        if (dev.OpenPropertyStore(0, out var store) != 0 || store == null) return null;
        try
        {
            var key = PKEY_Device_FriendlyName;
            if (store.GetValue(ref key, out var pv) != 0) return null;
            try { return pv.vt == 31 && pv.ptr != IntPtr.Zero ? Marshal.PtrToStringUni(pv.ptr) : null; }
            finally { PropVariantClear(ref pv); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    // ---------------------------------------------------------------- Apps

    /// <summary>Alle Apps mit Audio-Sitzung auf dem Standard-Ausgabegerät.</summary>
    public static List<AppAudio> GetApps()
    {
        var apps = new Dictionary<string, AppAudio>(StringComparer.OrdinalIgnoreCase);
        var enumerator = (IMMDeviceEnumerator)CoreAudio.CreateDeviceEnumerator();
        IMMDevice? device = null;
        IAudioSessionManager2? manager = null;
        IAudioSessionEnumerator? sessions = null;
        try
        {
            if (enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out device) != 0 || device == null) return new();
            var iid = typeof(IAudioSessionManager2).GUID;
            if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var obj) != 0 || obj is not IAudioSessionManager2 m) return new();
            manager = m;
            if (manager.GetSessionEnumerator(out sessions) != 0 || sessions == null) return new();
            sessions.GetCount(out int count);
            uint ownPid = (uint)Environment.ProcessId;

            for (int i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var ctrlObj) != 0 || ctrlObj is not IAudioSessionControl2 ctrl) continue;
                bool keep = false;
                try
                {
                    ctrl.GetState(out int state);
                    if (state == AudioSessionStateExpired) continue;
                    ctrl.GetProcessId(out uint pid);
                    if (pid == ownPid) continue;
                    bool system = ctrl.IsSystemSoundsSession() == 0;
                    if (ctrlObj is not ISimpleAudioVolume volume) continue;
                    ctrl.GetSessionInstanceIdentifier(out var instance);

                    string? exe = null, aumid = null;
                    if (!system) (exe, aumid) = Win32.GetProcessInfo(pid);
                    // TaskDock selbst (z. B. die Audio-Auswertung des Live-Hintergrunds) nicht anzeigen
                    if (exe != null && exe.EndsWith(@"\TaskDock.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    string key = system ? "system" : (exe ?? "pid:" + pid).ToLowerInvariant();

                    if (!apps.TryGetValue(key, out var app))
                    {
                        ctrl.GetDisplayName(out var display);
                        app = new AppAudio
                        {
                            Key = key,
                            ExePath = exe,
                            Aumid = aumid,
                            IsSystemSounds = system,
                            Name = system ? "Systemklänge" : NameFor(display, exe, aumid, pid),
                        };
                        apps[key] = app;
                    }
                    if (state == 1) app.IsActive = true;
                    app.Sessions.Add(new Session
                    {
                        InstanceId = instance ?? "",
                        Volume = volume,
                        Meter = ctrlObj as IAudioMeterInformation,
                        Control = ctrlObj,
                    });
                    keep = true;
                }
                catch { }
                finally
                {
                    if (!keep) Marshal.ReleaseComObject(ctrlObj);
                }
            }
        }
        catch (Exception ex) { Log.Error("Audio-Apps", ex); }
        finally
        {
            if (sessions != null) Marshal.ReleaseComObject(sessions);
            if (manager != null) Marshal.ReleaseComObject(manager);
            if (device != null) Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(enumerator);
        }
        return apps.Values
            .OrderBy(a => a.IsSystemSounds)
            .ThenByDescending(a => a.IsActive)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static string NameFor(string? display, string? exe, string? aumid, uint pid)
    {
        if (!string.IsNullOrWhiteSpace(display) && !display.StartsWith('@')) return display;
        if (aumid != null && ShellInterop.GetDisplayName(@"shell:AppsFolder\" + aumid) is { } appName) return appName;
        if (exe != null)
        {
            try
            {
                var desc = FileVersionInfo.GetVersionInfo(exe).FileDescription;
                if (!string.IsNullOrWhiteSpace(desc)) return desc.Trim();
            }
            catch { }
            return Path.GetFileNameWithoutExtension(exe);
        }
        try { return Process.GetProcessById((int)pid).ProcessName; } catch { return "App"; }
    }

    public static float GetVolume(AppAudio app)
    {
        foreach (var s in app.Sessions)
            if (s.Volume.GetMasterVolume(out float v) == 0) return v;
        return 1;
    }

    public static bool GetMuted(AppAudio app)
    {
        foreach (var s in app.Sessions)
            if (s.Volume.GetMute(out bool m) == 0) return m;
        return false;
    }

    public static void SetVolume(AppAudio app, float level)
    {
        var ctx = Guid.Empty;
        foreach (var s in app.Sessions)
        {
            try { s.Volume.SetMasterVolume(Math.Clamp(level, 0f, 1f), ref ctx); } catch { }
        }
    }

    public static void SetMuted(AppAudio app, bool muted)
    {
        var ctx = Guid.Empty;
        foreach (var s in app.Sessions)
        {
            try { s.Volume.SetMute(muted, ref ctx); } catch { }
        }
    }

    public static float GetPeak(AppAudio app)
    {
        float peak = 0;
        foreach (var s in app.Sessions)
        {
            try
            {
                if (s.Meter != null && s.Meter.GetPeakValue(out float p) == 0) peak = Math.Max(peak, p);
            }
            catch { }
        }
        return peak;
    }

    public static void Release(IEnumerable<AppAudio> apps)
    {
        foreach (var a in apps)
        {
            foreach (var s in a.Sessions) s.Release();
            a.Sessions.Clear();
        }
    }
}
