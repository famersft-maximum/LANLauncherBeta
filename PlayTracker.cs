using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Microsoft.Win32;

namespace LANLauncher;

/// <summary>
/// Следит, какая игра из библиотеки сейчас запущена, и считает время в игре.
/// Steam-игры определяются по ключу RunningAppID в реестре, остальные — по запущенному процессу.
/// </summary>
public sealed class PlayTracker
{
    public static PlayTracker Instance { get; } = new();

    private readonly DispatcherTimer _timer;
    private GameLibrary? _library;
    private DateTime _lastTick = DateTime.UtcNow;
    private DateTime _lastSave = DateTime.UtcNow;
    private bool _dirty;

    /// <summary>Игра, которая запущена прямо сейчас (или null).</summary>
    public GameEntry? Current { get; private set; }

    /// <summary>Когда лаунчер заметил запуск игры.</summary>
    public DateTime? StartedUtc { get; private set; }

    public TimeSpan Elapsed => StartedUtc is { } start ? DateTime.UtcNow - start : TimeSpan.Zero;

    /// <summary>Игра запустилась или закрылась.</summary>
    public event Action? Changed;

    private PlayTracker()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
        _timer.Tick += (_, _) => Poll();
    }

    /// <summary>Подключает библиотеку текущего профиля.</summary>
    public void Attach(GameLibrary library)
    {
        Flush();
        _library = library;
        Current = null;
        StartedUtc = null;
        _lastTick = DateTime.UtcNow;
        _timer.Start();
    }

    /// <summary>Сохраняет накопленное время (вызывается при выходе и смене профиля).</summary>
    public void Flush()
    {
        if (_dirty) _library?.Save();
        _dirty = false;
    }

    private void Poll()
    {
        var running = DetectRunning();
        var now = DateTime.UtcNow;

        if (!ReferenceEquals(running, Current))
        {
            Current = running;
            StartedUtc = running != null ? now : null;
            _lastTick = now;
            Changed?.Invoke();
        }

        if (Current != null)
        {
            var delta = (now - _lastTick).TotalSeconds;
            if (delta is > 0 and < 30)
            {
                Current.PlaySeconds += (long)Math.Round(delta);
                Current.LastPlayedUtc = now;
                Current.NotifyPlayChanged();
                _dirty = true;
            }
        }
        _lastTick = now;

        if (_dirty && (now - _lastSave).TotalSeconds >= 60)
        {
            _lastSave = now;
            Flush();
        }
    }

    private GameEntry? DetectRunning()
    {
        var library = _library;
        if (library == null) return null;

        try
        {
            // Steam записывает номер запущенной игры в реестр
            var value = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "RunningAppID", 0);
            var appId = value == null ? 0 : Convert.ToInt32(value);
            if (appId > 0)
            {
                var steamGame = library.Games.FirstOrDefault(g => g.Source == "Steam" && g.AppId == appId.ToString());
                if (steamGame != null) return steamGame;
            }
        }
        catch
        {
            // реестр недоступен — смотрим процессы
        }

        var local = library.Games.Where(g => g.Source != "Steam" && !string.IsNullOrWhiteSpace(g.Path)).ToList();
        if (local.Count == 0) return null;

        try
        {
            var processes = Process.GetProcesses();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var process in processes)
            {
                names.Add(process.ProcessName);
                process.Dispose();
            }
            return local.FirstOrDefault(g => names.Contains(System.IO.Path.GetFileNameWithoutExtension(g.Path)));
        }
        catch
        {
            return null;
        }
    }
}
