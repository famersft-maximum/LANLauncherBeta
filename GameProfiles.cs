using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Microsoft.Win32;

namespace LANLauncher;

/// <summary>
/// Профиль игры: какое разрешение и частоту включить на время игры, какие аргументы передать
/// и какие виджеты показать. После закрытия игры всё возвращается как было.
/// </summary>
public sealed class GameProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Новая игра";

    /// <summary>Путь к .exe или адрес вида steam://rungameid/730.</summary>
    public string Path { get; set; } = "";
    public string AppId { get; set; } = "";

    /// <summary>Имя процесса игры без .exe (по нему лаунчер понимает, что игра закрылась).</summary>
    public string ProcessName { get; set; } = "";
    public string Arguments { get; set; } = "";

    public bool ChangeDisplay { get; set; } = true;
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 960;
    public int RefreshRate { get; set; }
    public DisplayScaling Scaling { get; set; } = DisplayScaling.Stretch;

    /// <summary>Передать игре те же -w -h -freq -fullscreen, чтобы она запустилась в том же разрешении.</summary>
    public bool PassToGame { get; set; }

    public bool ControlWidgets { get; set; }
    public bool WidgetPerf { get; set; } = true;
    public bool WidgetCrosshair { get; set; }
    public bool WidgetNet { get; set; }

    [JsonIgnore]
    public string Summary
    {
        get
        {
            if (!ChangeDisplay) return "Без смены экрана";
            var mode = new DisplayMode(Width, Height, RefreshRate);
            return RefreshRate > 0 ? $"{mode.Resolution} · {RefreshRate} Гц · {mode.AspectText}" : $"{mode.Resolution} · {mode.AspectText}";
        }
    }
}

/// <summary>
/// Хранит профили и ведёт «игровую сессию»: включает режим экрана перед запуском игры,
/// следит за процессом и возвращает экран и виджеты, когда игра закрылась.
/// </summary>
public sealed class GameProfileService
{
    public static GameProfileService Instance { get; } = new();

    private sealed class SessionState
    {
        public bool HasDisplay { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int Hz { get; set; }
        public bool WidgetsSaved { get; set; }
        public bool PerfWas { get; set; }
        public bool CrosshairWas { get; set; }
        public bool NetWas { get; set; }
        public string Name { get; set; } = "";
        public string ProcessName { get; set; } = "";
        public string AppId { get; set; } = "";
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static string ProfilesFile => System.IO.Path.Combine(LauncherSettings.DataDir, "game_profiles.json");
    private static string SessionFile => System.IO.Path.Combine(LauncherSettings.DataDir, "game_session.json");

    private DispatcherTimer? _timer;
    private SessionState? _session;
    private DateTime _launchedAt;
    private bool _seen;
    private int _missing;

    public List<GameProfile> Profiles { get; private set; } = new();

    /// <summary>Игра, под которую сейчас включён особый режим (или null).</summary>
    public GameProfile? Active { get; private set; }

    /// <summary>Сессия началась или закончилась.</summary>
    public event Action? Changed;

    /// <summary>Сообщение для пользователя (например, монитор не принял режим).</summary>
    public event Action<string>? Notice;

    private GameProfileService() => Load();

    // ---------- Хранение ----------

    private void Load()
    {
        try
        {
            if (File.Exists(ProfilesFile))
                Profiles = JsonSerializer.Deserialize<List<GameProfile>>(File.ReadAllText(ProfilesFile)) ?? new();
        }
        catch (Exception ex)
        {
            Log.Error("GameProfiles.Load", ex);
            Profiles = new();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(LauncherSettings.DataDir);
            File.WriteAllText(ProfilesFile, JsonSerializer.Serialize(Profiles, JsonOptions));
        }
        catch (Exception ex)
        {
            Log.Error("GameProfiles.Save", ex);
        }
    }

    // ---------- Поиск и заготовки ----------

    /// <summary>Профиль, который относится к этой игре из библиотеки.</summary>
    public GameProfile? FindFor(GameEntry game)
    {
        foreach (var profile in Profiles)
        {
            if (!string.IsNullOrWhiteSpace(profile.Path) &&
                profile.Path.Equals(game.Path, StringComparison.OrdinalIgnoreCase)) return profile;

            if (game.Source == "Steam" && !string.IsNullOrWhiteSpace(game.AppId) && AppIdOf(profile) == game.AppId)
                return profile;
        }
        return null;
    }

    public static GameProfile FromLibraryGame(GameEntry game)
    {
        var profile = new GameProfile { Name = game.Name, Path = game.Path };
        if (game.Source == "Steam") profile.AppId = game.AppId;
        else profile.ProcessName = ProcessNameFromPath(game.Path);
        return profile;
    }

    public static GameProfile FromExe(string path) => new()
    {
        Name = System.IO.Path.GetFileNameWithoutExtension(path),
        Path = path,
        ProcessName = ProcessNameFromPath(path)
    };

    /// <summary>Готовый пресет для CS2: 4:3 растянуто на весь экран, и в Windows, и в самой игре.</summary>
    public static GameProfile Cs2Template()
    {
        var profile = new GameProfile
        {
            Name = "Counter-Strike 2",
            Path = "steam://rungameid/730",
            AppId = "730",
            ProcessName = "cs2",
            Width = 1280,
            Height = 960,
            Scaling = DisplayScaling.Stretch,
            PassToGame = true
        };

        var best = DisplayManager.GetModes().Where(m => m.Width == 1280 && m.Height == 960).OrderByDescending(m => m.Hz).FirstOrDefault();
        profile.RefreshRate = best.Hz;
        return profile;
    }

    private static string ProcessNameFromPath(string path) =>
        path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? System.IO.Path.GetFileNameWithoutExtension(path) : "";

    private static string ProcessNameOf(GameProfile profile)
    {
        var name = profile.ProcessName.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.Length > 0 ? name : ProcessNameFromPath(profile.Path);
    }

    internal static string AppIdOf(GameProfile profile)
    {
        if (!string.IsNullOrWhiteSpace(profile.AppId)) return profile.AppId.Trim();
        var match = Regex.Match(profile.Path, @"^steam://(?:rungameid|run)/(\d+)", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : "";
    }

    // ---------- Запуск ----------

    /// <summary>Аргументы командной строки: то, что добавляет профиль, и то, что вписал пользователь.</summary>
    public static string BuildArguments(GameProfile profile)
    {
        var parts = new List<string>();
        if (profile.PassToGame && profile.Width > 0 && profile.Height > 0)
        {
            parts.Add("-fullscreen");
            parts.Add($"-w {profile.Width}");
            parts.Add($"-h {profile.Height}");
            if (profile.RefreshRate > 0) parts.Add($"-freq {profile.RefreshRate}");
        }
        if (!string.IsNullOrWhiteSpace(profile.Arguments)) parts.Add(profile.Arguments.Trim());
        return string.Join(' ', parts);
    }

    /// <summary>Включает режим экрана, запускает игру и начинает следить за ней. Возвращает текст ошибки или null.</summary>
    public string? Launch(GameProfile profile)
    {
        var isSteam = profile.Path.StartsWith("steam://", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(profile.Path)) return "У профиля не указана игра.";
        if (!isSteam && !File.Exists(profile.Path)) return "Файл игры не найден: " + profile.Path;

        var arguments = BuildArguments(profile);
        BeginSession(profile);

        try
        {
            if (isSteam)
            {
                var appId = AppIdOf(profile);
                var uri = arguments.Length > 0 && appId.Length > 0
                    ? $"steam://run/{appId}//{Uri.EscapeDataString(arguments)}/"
                    : profile.Path;
                Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            }
            else
            {
                Process.Start(new ProcessStartInfo(profile.Path)
                {
                    UseShellExecute = true,
                    Arguments = arguments,
                    WorkingDirectory = System.IO.Path.GetDirectoryName(profile.Path) ?? Environment.CurrentDirectory
                });
            }
            LaunchSplash.Show(profile);
            return null;
        }
        catch (Exception ex)
        {
            Log.Error("GameProfiles.Launch", ex);
            EndSession();
            return "Не удалось запустить игру: " + ex.Message;
        }
    }

    // ---------- Игровая сессия ----------

    private void BeginSession(GameProfile profile)
    {
        if (Active != null) return; // экран уже переключён под игру

        var state = new SessionState
        {
            Name = profile.Name,
            ProcessName = ProcessNameOf(profile),
            AppId = AppIdOf(profile)
        };

        if (profile.ChangeDisplay && profile.Width > 0 && profile.Height > 0)
        {
            var before = DisplayManager.GetCurrent();
            var error = DisplayManager.Apply(new DisplayMode(profile.Width, profile.Height, profile.RefreshRate), profile.Scaling);
            if (error != null)
            {
                Notice?.Invoke(error);
            }
            else if (before is { } original)
            {
                state.HasDisplay = true;
                state.Width = original.Width;
                state.Height = original.Height;
                state.Hz = original.Hz;
            }
        }

        if (profile.ControlWidgets)
        {
            var settings = App.Settings;
            state.WidgetsSaved = true;
            state.PerfWas = settings.PerfEnabled;
            state.CrosshairWas = settings.CrosshairEnabled;
            state.NetWas = settings.NetEnabled;

            settings.PerfEnabled = profile.WidgetPerf;
            settings.CrosshairEnabled = profile.WidgetCrosshair;
            settings.NetEnabled = profile.WidgetNet;
            SafeApplyWidgets();
        }

        Attach(profile, state);
        SaveSession(state);
    }

    private void Attach(GameProfile profile, SessionState state)
    {
        _session = state;
        Active = profile;
        _launchedAt = DateTime.UtcNow;
        _seen = false;
        _missing = 0;

        _timer ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _timer.Start();
        Changed?.Invoke();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var profile = Active;
        if (profile == null)
        {
            _timer?.Stop();
            return;
        }

        if (IsRunning(profile))
        {
            _seen = true;
            _missing = 0;
            return;
        }

        if (!_seen)
        {
            // Игра так и не запустилась (отменили запуск, ошибка в Steam) — возвращаем экран
            if ((DateTime.UtcNow - _launchedAt).TotalSeconds > 120) EndSession();
            return;
        }

        if (++_missing >= 2) EndSession(); // игра закрыта
    }

    internal static bool IsRunning(GameProfile profile)
    {
        var name = ProcessNameOf(profile);
        if (name.Length > 0)
        {
            try
            {
                var found = Process.GetProcessesByName(name);
                var any = found.Length > 0;
                foreach (var process in found) process.Dispose();
                return any;
            }
            catch
            {
                return false;
            }
        }

        var appId = AppIdOf(profile);
        if (appId.Length > 0)
        {
            try
            {
                var value = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "RunningAppID", 0);
                return value != null && Convert.ToInt32(value).ToString() == appId;
            }
            catch
            {
                return false;
            }
        }
        return false;
    }

    /// <summary>Игра закрыта: возвращаем разрешение, частоту и виджеты.</summary>
    public void EndSession()
    {
        _timer?.Stop();
        var state = _session;
        _session = null;
        Active = null;

        if (state != null) Restore(state);
        DeleteSession();
        Changed?.Invoke();
    }

    private void Restore(SessionState state)
    {
        if (state.HasDisplay)
        {
            var error = DisplayManager.Apply(new DisplayMode(state.Width, state.Height, state.Hz));
            if (error != null) Notice?.Invoke("Не удалось вернуть экран: " + error);
        }

        if (state.WidgetsSaved)
        {
            var settings = App.Settings;
            settings.PerfEnabled = state.PerfWas;
            settings.CrosshairEnabled = state.CrosshairWas;
            settings.NetEnabled = state.NetWas;
            settings.Save();
            SafeApplyWidgets();
        }
    }

    private static void SafeApplyWidgets()
    {
        try { WidgetManager.Instance.Apply(); }
        catch (Exception ex) { Log.Error("GameProfiles.Widgets", ex); }
    }

    /// <summary>Лаунчер закрывают. Если игра ещё идёт, экран не трогаем — вернём при следующем запуске.</summary>
    public void Shutdown()
    {
        _timer?.Stop();
        if (Active == null) return;

        if (IsRunning(Active)) return; // сессия останется в файле
        EndSession();
    }

    /// <summary>После сбоя лаунчера экран мог остаться в «игровом» режиме — возвращаем его.</summary>
    public void RecoverIfNeeded()
    {
        try
        {
            if (!File.Exists(SessionFile)) return;
            var state = JsonSerializer.Deserialize<SessionState>(File.ReadAllText(SessionFile));
            if (state == null) { DeleteSession(); return; }

            var profile = new GameProfile { Name = state.Name, ProcessName = state.ProcessName, AppId = state.AppId };
            if (IsRunning(profile))
            {
                // Игра всё ещё идёт — продолжаем следить, экран вернём после неё
                Attach(profile, state);
                _seen = true;
                return;
            }

            Restore(state);
            DeleteSession();
        }
        catch (Exception ex)
        {
            Log.Error("GameProfiles.Recover", ex);
        }
    }

    private static void SaveSession(SessionState state)
    {
        try
        {
            Directory.CreateDirectory(LauncherSettings.DataDir);
            File.WriteAllText(SessionFile, JsonSerializer.Serialize(state, JsonOptions));
        }
        catch (Exception ex)
        {
            Log.Error("GameProfiles.SaveSession", ex);
        }
    }

    private static void DeleteSession()
    {
        try { if (File.Exists(SessionFile)) File.Delete(SessionFile); }
        catch { /* не критично */ }
    }
}
