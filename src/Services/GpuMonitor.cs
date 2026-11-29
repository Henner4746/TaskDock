using System.Runtime.InteropServices;
using System.Text;

namespace TaskDock.Services;

public sealed record GpuSample(double Load, double? TempC, double? VramUsedGb, double? VramTotalGb, string? Name);

/// <summary>
/// Grafikkarten-Auslastung. NVIDIA: über die Treiber-Schnittstelle NVML (Last, Temperatur, Grafikspeicher).
/// Andere Karten: Windows-Leistungsindikator "GPU Engine … 3D" (nur Last) – wie im Task-Manager.
/// </summary>
internal static class GpuMonitor
{
    private static readonly object Gate = new();
    private static bool _initialized, _nvml;
    private static IntPtr _device, _pdhQuery, _pdhCounter;
    private static string? _name;
    private static GpuSample? _last;
    private static DateTime _lastAt;

    /// <summary>Aktueller Wert (höchstens alle 0,5 s neu gemessen); null, wenn keine Grafikkarte lesbar ist.</summary>
    public static GpuSample? Read()
    {
        lock (Gate)
        {
            if (_last != null && (DateTime.UtcNow - _lastAt).TotalMilliseconds < 500) return _last;
            if (!_initialized) Init();
            try
            {
                _last = _nvml ? ReadNvml() : _pdhCounter != IntPtr.Zero ? ReadPdh() : null;
            }
            catch (Exception ex)
            {
                Log.Error("GPU lesen", ex);
                _last = null;
            }
            _lastAt = DateTime.UtcNow;
            return _last;
        }
    }

    private static void Init()
    {
        _initialized = true;
        try
        {
            if (nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out _device) == 0)
            {
                _nvml = true;
                var sb = new StringBuilder(96);
                if (nvmlDeviceGetName(_device, sb, (uint)sb.Capacity) == 0) _name = sb.ToString();
                Log.Write($"GPU über NVML: {_name}");
                return;
            }
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        catch (Exception ex) { Log.Error("NVML", ex); }

        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out _pdhQuery) == 0
                && PdhAddEnglishCounter(_pdhQuery, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _pdhCounter) == 0)
            {
                PdhCollectQueryData(_pdhQuery); // erster Messpunkt
                Log.Write("GPU über Leistungsindikatoren");
            }
            else _pdhCounter = IntPtr.Zero;
        }
        catch (Exception ex) { Log.Error("GPU-Leistungsindikator", ex); _pdhCounter = IntPtr.Zero; }
    }

    private static GpuSample ReadNvml()
    {
        double load = nvmlDeviceGetUtilizationRates(_device, out var util) == 0 ? util.gpu / 100.0 : 0;
        double? temp = nvmlDeviceGetTemperature(_device, 0, out uint t) == 0 ? t : null;
        double? used = null, total = null;
        if (nvmlDeviceGetMemoryInfo(_device, out var mem) == 0 && mem.total > 0)
        {
            used = mem.used / 1024.0 / 1024 / 1024;
            total = mem.total / 1024.0 / 1024 / 1024;
        }
        return new GpuSample(Math.Clamp(load, 0, 1), temp, used, total, _name);
    }

    private static GpuSample? ReadPdh()
    {
        if (PdhCollectQueryData(_pdhQuery) != 0) return null;
        uint size = 0;
        int status = PdhGetFormattedCounterArray(_pdhCounter, PDH_FMT_DOUBLE, ref size, out uint count, IntPtr.Zero);
        if (status != PDH_MORE_DATA || size == 0) return new GpuSample(0, null, null, null, null);
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(_pdhCounter, PDH_FMT_DOUBLE, ref size, out count, buffer) != 0) return null;
            // pro Prozess eine Instanz – zusammenzählen (wie der Task-Manager), höchstens 100 %
            double sum = 0;
            int itemSize = IntPtr.Size + 16;
            for (int i = 0; i < count; i++)
            {
                var item = buffer + i * itemSize;
                uint cstatus = (uint)Marshal.ReadInt32(item + IntPtr.Size);
                if (cstatus is 0 or 1) sum += BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item + IntPtr.Size + 8));
            }
            return new GpuSample(Math.Clamp(sum / 100.0, 0, 1), null, null, null, null);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    // ------------------------------------------------------------------ NVML

    [StructLayout(LayoutKind.Sequential)] private struct NvmlUtilization { public uint gpu, memory; }
    [StructLayout(LayoutKind.Sequential)] private struct NvmlMemory { public ulong total, free, used; }

    [DllImport("nvml.dll")] private static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out NvmlUtilization utilization);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetTemperature(IntPtr device, int sensor, out uint temp);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out NvmlMemory memory);
    [DllImport("nvml.dll", CharSet = CharSet.Ansi)] private static extern int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);

    // ------------------------------------------------------------------ PDH

    private const uint PDH_FMT_DOUBLE = 0x00000200;
    private const int PDH_MORE_DATA = unchecked((int)0x800007D2);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);
}
