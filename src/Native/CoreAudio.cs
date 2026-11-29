using System.Runtime.InteropServices;

namespace TaskDock.Native;

/// <summary>Liest und ändert die Lautstärke des Standard-Ausgabegeräts.</summary>
internal static class CoreAudio
{
    private static readonly Type EnumeratorType = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!;

    /// <summary>
    /// Erzeugt den Windows-Audio-Geräte-Enumerator. Bewusst über die CLSID statt über eine [ComImport]-Klasse:
    /// mehrere solche Klassen mit derselben GUID in einem Programm verwechselt .NET untereinander.
    /// </summary>
    public static object CreateDeviceEnumerator() => Activator.CreateInstance(EnumeratorType)!;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? endpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? iface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid eventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid eventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    private const int eRender = 0, eMultimedia = 1, CLSCTX_ALL = 23;

    private static IAudioEndpointVolume? GetEndpoint()
    {
        var enumerator = (IMMDeviceEnumerator)CreateDeviceEnumerator();
        try
        {
            if (enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out var device) != 0 || device == null) return null;
            try
            {
                var iid = typeof(IAudioEndpointVolume).GUID;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var obj) != 0 || obj == null) return null;
                return (IAudioEndpointVolume)obj;
            }
            finally { Marshal.ReleaseComObject(device); }
        }
        finally { Marshal.ReleaseComObject(enumerator); }
    }

    public static (float Level, bool Muted)? Get()
    {
        try
        {
            var ep = GetEndpoint();
            if (ep == null) return null;
            try
            {
                ep.GetMasterVolumeLevelScalar(out float level);
                ep.GetMute(out bool muted);
                return (level, muted);
            }
            finally { Marshal.ReleaseComObject(ep); }
        }
        catch { return null; }
    }

    public static void Change(float delta)
    {
        try
        {
            var ep = GetEndpoint();
            if (ep == null) return;
            try
            {
                var ctx = Guid.Empty;
                ep.GetMasterVolumeLevelScalar(out float level);
                ep.SetMasterVolumeLevelScalar(Math.Clamp(level + delta, 0f, 1f), ref ctx);
                if (delta > 0)
                {
                    ep.GetMute(out bool muted);
                    if (muted) ep.SetMute(false, ref ctx);
                }
            }
            finally { Marshal.ReleaseComObject(ep); }
        }
        catch { }
    }

    public static void Set(float level)
    {
        try
        {
            var ep = GetEndpoint();
            if (ep == null) return;
            try
            {
                var ctx = Guid.Empty;
                ep.SetMasterVolumeLevelScalar(Math.Clamp(level, 0f, 1f), ref ctx);
            }
            finally { Marshal.ReleaseComObject(ep); }
        }
        catch { }
    }

    public static void SetMute(bool muted)
    {
        try
        {
            var ep = GetEndpoint();
            if (ep == null) return;
            try
            {
                var ctx = Guid.Empty;
                ep.SetMute(muted, ref ctx);
            }
            finally { Marshal.ReleaseComObject(ep); }
        }
        catch { }
    }

    public static void ToggleMute()
    {
        try
        {
            var ep = GetEndpoint();
            if (ep == null) return;
            try
            {
                var ctx = Guid.Empty;
                ep.GetMute(out bool muted);
                ep.SetMute(!muted, ref ctx);
            }
            finally { Marshal.ReleaseComObject(ep); }
        }
        catch { }
    }
}
