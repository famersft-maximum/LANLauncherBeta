using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace LANLauncher;

/// <summary>
/// Режим «перед игрой»: план питания «Высокая производительность», освобождение памяти,
/// сброс DNS и закрытие лишних программ. Чтобы вернуть всё как было, есть Restore.
/// </summary>
public static class GameBoost
{
    private const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";

    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr process);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, int[] value, uint winIni);

    private static string? _previousPlan;
    private static DispatcherTimer? _watch;
    private static DateTime _boostedAt;

    public static bool IsActive { get; private set; }

    /// <summary>Применяет выбранное в настройках. Возвращает короткий отчёт.</summary>
    public static async Task<string> ApplyAsync()
    {
        var settings = App.Settings;
        var done = new List<string>();

        if (settings.BoostPower)
        {
            _previousPlan ??= await ReadActivePlanAsync();
            if (await RunAsync("powercfg", "-setactive " + HighPerformance) == 0) done.Add("план питания: высокая производительность");
        }

        if (settings.BoostKillApps)
        {
            var killed = await Task.Run(() => KillApps(settings.BoostKillList));
            if (killed > 0) done.Add($"закрыто программ: {killed}");
        }

        if (settings.BoostDns && await RunAsync("ipconfig", "/flushdns") == 0) done.Add("кэш DNS сброшен");

        if (settings.BoostMemory)
        {
            var freed = await Task.Run(FreeMemory);
            done.Add($"память освобождена у {freed} процессов");
        }

        IsActive = true;
        _boostedAt = DateTime.UtcNow;
        StartWatching();
        return done.Count == 0 ? "Нечего применять: включи хотя бы один пункт." : "Готово: " + string.Join("; ", done) + ".";
    }

    /// <summary>Возвращает прежний план питания.</summary>
    public static async Task<string> RestoreAsync()
    {
        _watch?.Stop();
        IsActive = false;

        if (string.IsNullOrWhiteSpace(_previousPlan)) return "Менять нечего: режим не был включён.";
        var code = await RunAsync("powercfg", "-setactive " + _previousPlan);
        _previousPlan = null;
        return code == 0 ? "Прежний план питания возвращён." : "Не удалось вернуть план питания.";
    }

    /// <summary>Если буст включился автоматически, следим за игрой и сами возвращаем план питания, когда она закрылась.</summary>
    private static void StartWatching()
    {
        _watch ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _watch.Tick -= OnWatchTick;
        _watch.Tick += OnWatchTick;
        _watch.Start();
    }

    private static async void OnWatchTick(object? sender, EventArgs e)
    {
        if (!App.Settings.BoostAuto || !IsActive) return;
        if ((DateTime.UtcNow - _boostedAt).TotalSeconds < 120) return;
        if (PlayTracker.Instance.Current != null || GameProfileService.Instance.Active != null) return;

        try { await RestoreAsync(); }
        catch (Exception ex) { Log.Error("GameBoost.Restore", ex); }
    }

    // ---------- Мышь ----------

    /// <summary>Выключает или возвращает ускорение указателя прямо сейчас.</summary>
    public static bool SetMouseAcceleration(bool enabled)
    {
        try
        {
            // acceleration: порог 1, порог 2, включено; по умолчанию в Windows 6/10/1
            var values = enabled ? new[] { 6, 10, 1 } : new[] { 0, 0, 0 };
            return SystemParametersInfo(0x0004, 0, values, 0x01 | 0x02);
        }
        catch (Exception ex)
        {
            Log.Error("GameBoost.Mouse", ex);
            return false;
        }
    }

    // ---------- Внутреннее ----------

    private static int KillApps(string list)
    {
        var killed = 0;
        foreach (var raw in list.Split(',', ';', ' '))
        {
            var name = raw.Trim();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            if (name.Length == 0) continue;

            foreach (var process in Process.GetProcessesByName(name))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                    killed++;
                }
                catch
                {
                    // нет доступа к процессу
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
        return killed;
    }

    private static int FreeMemory()
    {
        var count = 0;
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (EmptyWorkingSet(process.Handle)) count++;
            }
            catch
            {
                // системный процесс
            }
            finally
            {
                process.Dispose();
            }
        }
        return count;
    }

    private static async Task<string?> ReadActivePlanAsync()
    {
        var output = await CaptureAsync("powercfg", "-getactivescheme");
        var match = Regex.Match(output, "([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})");
        return match.Success ? match.Groups[1].Value : null;
    }

    private static Task<int> RunAsync(string file, string arguments) => Task.Run(() =>
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(file, arguments) { CreateNoWindow = true, UseShellExecute = false });
            process?.WaitForExit(15000);
            return process?.ExitCode ?? -1;
        }
        catch (Exception ex)
        {
            Log.Error("GameBoost.Run " + file, ex);
            return -1;
        }
    });

    private static Task<string> CaptureAsync(string file, string arguments) => Task.Run(() =>
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(file, arguments)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true
            });
            if (process == null) return "";
            var text = process.StandardOutput.ReadToEnd();
            process.WaitForExit(10000);
            return text;
        }
        catch
        {
            return "";
        }
    });
}
