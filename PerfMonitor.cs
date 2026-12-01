using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace LANLauncher;

/// <summary>Одно измерение. null — данных нет (показываем прочерк).</summary>
public sealed record PerfSnapshot(double? Fps, double? Cpu, double? Gpu, double? GpuTemp,
    double? RamPercent, double? RamUsedGb, double? VramUsedGb);

/// <summary>
/// Собирает показатели для оверлея:
/// CPU — счётчики системы; GPU — счётчики «GPU Engine» (любая видеокарта);
/// температура — NVIDIA через NVML; FPS — события Present через ETW (нужны права администратора).
/// </summary>
public sealed class PerfMonitor
{
    private static readonly Guid DxgiProvider = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9Provider = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    public event Action<PerfSnapshot>? Updated;

    private DispatcherTimer? _timer;
    private bool _wantFps, _wantCpu, _wantGpu, _wantTemp, _wantRam, _wantVram;

    // CPU
    private ulong _lastIdle, _lastTotal;
    private double _cpu;

    // GPU
    private CancellationTokenSource? _gpuCts;
    private double _gpuLoad = double.NaN;
    private double _gpuTemp = double.NaN;
    private double _vram = double.NaN;
    private PerformanceCounterCategory? _vramCategory;
    private Dictionary<string, CounterSample> _gpuPrevious = new();
    private PerformanceCounterCategory? _gpuCategory;

    // FPS
    private TraceEventSession? _session;
    private sealed class FrameCounter
    {
        public int Count;
        public double Last;
    }

    private readonly ConcurrentDictionary<int, FrameCounter> _frames = new();
    private readonly Dictionary<int, string> _processNames = new();
    private readonly Dictionary<int, double> _fps = new();
    private DateTime _fpsStamp = DateTime.UtcNow;

    /// <summary>Запущен ли лаунчер от имени администратора (без этого FPS получить нельзя).</summary>
    public static bool IsElevated
    {
        get
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }
    }

    // ---------- Управление ----------

    public void Configure(bool fps, bool cpu, bool gpu, bool gpuTemp, bool ram, bool vram)
    {
        _wantFps = fps;
        _wantCpu = cpu;
        _wantGpu = gpu;
        _wantTemp = gpuTemp;
        _wantRam = ram;
        _wantVram = vram;

        if (!(fps || cpu || gpu || gpuTemp || ram || vram))
        {
            Stop();
            return;
        }

        if (_timer == null)
        {
            ReadCpu(); // первое чтение — «прогрев», значение берётся со следующего
            _fpsStamp = DateTime.UtcNow;
            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
            _timer.Tick += OnTick;
            _timer.Start();
        }

        if (fps) StartFps(); else StopFps();
        if (gpu || gpuTemp || vram) StartGpu(); else StopGpu();
    }

    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
        StopFps();
        StopGpu();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        double? cpu = _wantCpu ? ReadCpu() : null;
        double? gpu = null, temp = null;

        var load = Volatile.Read(ref _gpuLoad);
        var heat = Volatile.Read(ref _gpuTemp);
        if (_wantGpu && !double.IsNaN(load)) gpu = load;
        if (_wantTemp && !double.IsNaN(heat)) temp = heat;

        double? fps = _wantFps ? ReadFps() : null;

        double? ramPercent = null, ramUsed = null, vramUsed = null;
        if (_wantRam && ReadRam() is { } ram)
        {
            ramPercent = ram.Percent;
            ramUsed = ram.UsedGb;
        }
        var vramValue = Volatile.Read(ref _vram);
        if (_wantVram && !double.IsNaN(vramValue)) vramUsed = vramValue;

        Updated?.Invoke(new PerfSnapshot(fps, cpu, gpu, temp, ramPercent, ramUsed, vramUsed));
    }

    // ---------- CPU ----------

    private static ulong ToUlong(FILETIME value) => ((ulong)(uint)value.dwHighDateTime << 32) | (uint)value.dwLowDateTime;

    private double ReadCpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return _cpu;

        var idleNow = ToUlong(idle);
        var totalNow = ToUlong(kernel) + ToUlong(user); // время ядра уже включает простой
        var idleDelta = idleNow - _lastIdle;
        var totalDelta = totalNow - _lastTotal;
        _lastIdle = idleNow;
        _lastTotal = totalNow;

        if (totalDelta > 0 && _lastTotal != totalDelta)
            _cpu = Math.Clamp((1.0 - (double)idleDelta / totalDelta) * 100.0, 0, 100);
        return _cpu;
    }

    // ---------- Память ----------

    private static (double Percent, double UsedGb)? ReadRam()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status)) return null;
        return (status.MemoryLoad, (status.TotalPhys - status.AvailPhys) / 1073741824.0);
    }

    /// <summary>Занятая видеопамять (в гигабайтах) — у любой видеокарты, через счётчики Windows.</summary>
    private double? ReadVramGb()
    {
        try
        {
            _vramCategory ??= new PerformanceCounterCategory("GPU Adapter Memory");
            var data = _vramCategory.ReadCategory();
            if (!data.Contains("Dedicated Usage")) return null;

            double best = 0;
            foreach (DictionaryEntry entry in data["Dedicated Usage"])
            {
                var instance = (InstanceData)entry.Value!;
                best = Math.Max(best, instance.RawValue);
            }
            return best > 0 ? best / 1073741824.0 : null;
        }
        catch
        {
            return null;
        }
    }

    // ---------- GPU ----------

    private void StartGpu()
    {
        if (_gpuCts != null) return;
        var cts = _gpuCts = new CancellationTokenSource();

        Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    if (_wantGpu) Volatile.Write(ref _gpuLoad, ReadGpuLoad() ?? double.NaN);
                    if (_wantTemp) Volatile.Write(ref _gpuTemp, Nvml.ReadTemperature() ?? double.NaN);
                    if (_wantVram) Volatile.Write(ref _vram, ReadVramGb() ?? double.NaN);
                }
                catch
                {
                    // показатель просто останется прочерком
                }

                try { await Task.Delay(1000, cts.Token); }
                catch (OperationCanceledException) { break; }
            }
        });
    }

    private void StopGpu()
    {
        _gpuCts?.Cancel();
        _gpuCts = null;
        Volatile.Write(ref _gpuLoad, double.NaN);
        Volatile.Write(ref _gpuTemp, double.NaN);
        Volatile.Write(ref _vram, double.NaN);
        _gpuPrevious = new Dictionary<string, CounterSample>();
    }

    private static readonly Regex GpuInstance = new(@"luid_(0x[0-9a-fA-F]+_0x[0-9a-fA-F]+)_phys_(\d+)", RegexOptions.Compiled);

    /// <summary>Загрузка 3D-движка видеокарты — то же число, что показывает диспетчер задач.</summary>
    private double? ReadGpuLoad()
    {
        try
        {
            _gpuCategory ??= new PerformanceCounterCategory("GPU Engine");
            var data = _gpuCategory.ReadCategory();
            if (!data.Contains("Utilization Percentage")) return null;

            var collection = data["Utilization Percentage"];
            var current = new Dictionary<string, CounterSample>();
            var perGpu = new Dictionary<string, double>();

            foreach (DictionaryEntry entry in collection)
            {
                var name = (string)entry.Key;
                var instance = (InstanceData)entry.Value!;
                current[name] = instance.Sample;

                if (!name.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase)) continue;
                if (!_gpuPrevious.TryGetValue(name, out var previous)) continue;

                var value = CounterSample.Calculate(previous, instance.Sample);
                var match = GpuInstance.Match(name);
                var key = match.Success ? match.Value : "gpu";
                perGpu[key] = perGpu.GetValueOrDefault(key) + value;
            }

            _gpuPrevious = current;
            return perGpu.Count == 0 ? null : Math.Clamp(perGpu.Values.Max(), 0, 100);
        }
        catch
        {
            return null;
        }
    }

    // ---------- FPS ----------

    private void StartFps()
    {
        if (_session != null) return;

        try
        {
            var session = new TraceEventSession("LANLauncherFps");
            session.EnableProvider(DxgiProvider, TraceEventLevel.Informational, ulong.MaxValue);
            session.EnableProvider(D3D9Provider, TraceEventLevel.Informational, ulong.MaxValue);
            session.Source.AllEvents += OnEtwEvent;
            _session = session;

            new Thread(() =>
            {
                try { session.Source.Process(); }
                catch { /* сессия остановлена */ }
            })
            { IsBackground = true, Name = "LAN FPS" }.Start();
        }
        catch
        {
            // нет прав администратора — FPS будет прочерком
            _session?.Dispose();
            _session = null;
        }
    }

    private void StopFps()
    {
        var session = _session;
        _session = null;
        try { session?.Dispose(); } catch { /* уже остановлена */ }
        _frames.Clear();
        _fps.Clear();
    }

    private void OnEtwEvent(TraceEvent data)
    {
        // DXGI: Present_Start (42). Direct3D 9: Present_Start (1).
        if (data.ProviderGuid == DxgiProvider)
        {
            if ((int)data.ID != 42) return;
        }
        else if (data.ProviderGuid == D3D9Provider)
        {
            if ((int)data.ID != 1) return;
        }
        else
        {
            return;
        }

        var counter = _frames.GetOrAdd(data.ProcessID, _ => new FrameCounter());
        var time = data.TimeStampRelativeMSec;

        // Один и тот же кадр могут сообщить сразу два слоя (например, Direct3D 9 и DXGI) с разницей в микросекунды —
        // это дубль, его не считаем. Иначе FPS получался завышенным в разы.
        if (time >= counter.Last && time - counter.Last < 0.5) return;
        counter.Last = time;
        Interlocked.Increment(ref counter.Count);
    }

    private static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "csrss", "searchhost", "shellexperiencehost", "startmenuexperiencehost",
        "applicationframehost", "textinputhost", "lockapp", "taskmgr", "widgets", "systemsettings"
    };

    private bool IsNotAGame(int pid)
    {
        if (pid == Environment.ProcessId) return true; // сам лаунчер
        if (!_processNames.TryGetValue(pid, out var name))
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                name = process.ProcessName;
            }
            catch
            {
                name = "";
            }
            if (_processNames.Count > 64) _processNames.Clear();
            _processNames[pid] = name;
        }
        return name.Length == 0 || NotGames.Contains(name);
    }

    private double? ReadFps()
    {
        var now = DateTime.UtcNow;
        var seconds = Math.Max(0.1, (now - _fpsStamp).TotalSeconds);
        _fpsStamp = now;

        foreach (var pair in _frames.ToArray())
        {
            var count = Interlocked.Exchange(ref pair.Value.Count, 0);
            var instant = count / seconds;
            _fps[pair.Key] = _fps.TryGetValue(pair.Key, out var old) ? old * 0.4 + instant * 0.6 : instant;
        }

        foreach (var key in _fps.Keys.ToArray())
        {
            if (_fps[key] < 0.5) _fps.Remove(key);
        }

        // FPS показываем только для окна, которое сейчас в фокусе. Рабочий стол, проводник и сам лаунчер — не игры,
        // для них честнее показать прочерк, чем чужие кадры.
        GetWindowThreadProcessId(GetForegroundWindow(), out var foreground);
        var pid = (int)foreground;
        if (IsNotAGame(pid)) return null;
        return _fps.TryGetValue(pid, out var value) && value >= 1 ? value : null;
    }
}

/// <summary>Температура видеокарты NVIDIA через библиотеку драйвера (nvml.dll).</summary>
internal static class Nvml
{
    private static bool _initialized;
    private static bool _failed;

    static Nvml()
    {
        try { NativeLibrary.SetDllImportResolver(typeof(Nvml).Assembly, Resolve); }
        catch { /* уже установлен */ }
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != "nvml.dll") return IntPtr.Zero;
        foreach (var candidate in new[] { "nvml.dll", @"C:\Program Files\NVIDIA Corporation\NVSMI\nvml.dll" })
        {
            if (NativeLibrary.TryLoad(candidate, out var handle)) return handle;
        }
        return IntPtr.Zero;
    }

    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")]
    private static extern int NvmlInit();

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2")]
    private static extern int NvmlGetCount(out uint count);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")]
    private static extern int NvmlGetHandle(uint index, out IntPtr device);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")]
    private static extern int NvmlGetTemperature(IntPtr device, int sensor, out uint temperature);

    /// <summary>Самая высокая температура среди видеокарт NVIDIA или null, если их нет.</summary>
    public static double? ReadTemperature()
    {
        if (_failed) return null;
        try
        {
            if (!_initialized)
            {
                if (NvmlInit() != 0) { _failed = true; return null; }
                _initialized = true;
            }

            if (NvmlGetCount(out var count) != 0 || count == 0) return null;

            double? best = null;
            for (uint i = 0; i < count; i++)
            {
                if (NvmlGetHandle(i, out var device) != 0) continue;
                if (NvmlGetTemperature(device, 0, out var temperature) != 0) continue;
                if (best == null || temperature > best) best = temperature;
            }
            return best;
        }
        catch (DllNotFoundException)
        {
            _failed = true;
            return null;
        }
        catch
        {
            return null;
        }
    }
}
