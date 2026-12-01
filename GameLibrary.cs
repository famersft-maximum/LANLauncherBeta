using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows.Media;
using Microsoft.Win32;

namespace LANLauncher;

/// <summary>Игра в библиотеке. Формат файла совместим с прежней версией лаунчера.</summary>
public sealed class GameEntry : INotifyPropertyChanged
{
    private bool _favorite;
    private bool _coverRequested;
    private ImageSource? _cover;
    private ImageSource? _icon;
    private Stretch _coverStretch = Stretch.UniformToFill;
    private Brush? _coverBackground;
    private Brush? _fallback;

    public string Name { get; set; } = "Новая игра";
    public string Path { get; set; } = "";
    public string Source { get; set; } = "Local";
    public string AppId { get; set; } = "";
    public string CoverUrl { get; set; } = "";

    /// <summary>Сколько секунд игра была запущена (считает лаунчер).</summary>
    public long PlaySeconds { get; set; }

    /// <summary>Когда игру запускали в последний раз.</summary>
    public DateTime? LastPlayedUtc { get; set; }

    public bool Favorite
    {
        get => _favorite;
        set
        {
            if (_favorite == value) return;
            _favorite = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Favorite)));
        }
    }

    // ---------- Оформление плитки (в файл не сохраняется) ----------

    /// <summary>Картинка игры. Загружается в фоне при первом обращении.</summary>
    [JsonIgnore]
    public ImageSource? Cover
    {
        get
        {
            if (!_coverRequested)
            {
                _coverRequested = true;
                CoverLoader.Request(this);
            }
            return _cover;
        }
    }

    [JsonIgnore] public bool NoCover => _cover == null;
    [JsonIgnore] public Stretch CoverStretch => _coverStretch;
    [JsonIgnore] public Brush CoverBackground => _coverBackground ?? FallbackBrush;
    [JsonIgnore] public ImageSource? Icon => _icon;
    [JsonIgnore] public bool HasIcon => _icon != null;

    /// <summary>Первая буква названия — для заглушки.</summary>
    [JsonIgnore]
    public string Initial => Name.FirstOrDefault(char.IsLetterOrDigit).ToString().ToUpperInvariant();

    /// <summary>Тёплый градиент, цвет зависит от названия: у каждой игры свой оттенок.</summary>
    [JsonIgnore]
    public Brush FallbackBrush
    {
        get
        {
            if (_fallback != null) return _fallback;

            uint hash = 2166136261;
            foreach (var ch in Name) hash = (hash ^ ch) * 16777619;

            var hue = 8 + hash % 40;
            var first = ColorMath.FromHsv(hue, 0.62, 0.36);
            var second = ColorMath.FromHsv(hue + 10, 0.72, 0.15);
            var brush = new LinearGradientBrush(first, second, 55);
            brush.Freeze();
            _fallback = brush;
            return brush;
        }
    }

    [JsonIgnore]
    public string PlayTimeText
    {
        get
        {
            var span = TimeSpan.FromSeconds(PlaySeconds);
            if (span.TotalMinutes < 1) return "не играл";
            return span.TotalHours >= 1 ? $"{(int)span.TotalHours} ч {span.Minutes} мин" : $"{span.Minutes} мин";
        }
    }

    [JsonIgnore]
    public string LastPlayedText
    {
        get
        {
            if (LastPlayedUtc is not { } last) return "ещё не запускал";
            var days = (DateTime.UtcNow.Date - last.Date).Days;
            return days <= 0 ? "сегодня" : days == 1 ? "вчера" : $"{days} дн. назад";
        }
    }

    /// <summary>Строка под названием на плитке: магазин и время в игре.</summary>
    [JsonIgnore]
    public string Subtitle => PlaySeconds >= 60 ? $"{Source} · {PlayTimeText}" : Source;

    internal void NotifyPlayChanged()
    {
        foreach (var name in new[] { nameof(PlayTimeText), nameof(LastPlayedText), nameof(Subtitle) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    internal void SetCover(CoverResult result)
    {
        if (result.IsIcon)
        {
            _icon = result.Image;
        }
        else
        {
            _cover = result.Image;
            _coverStretch = result.Stretch;
            if (result.Average is { } average)
            {
                var dark = Color.FromRgb((byte)(average.R * 0.5), (byte)(average.G * 0.5), (byte)(average.B * 0.5));
                var darker = Color.FromRgb((byte)(average.R * 0.25), (byte)(average.G * 0.25), (byte)(average.B * 0.25));
                var brush = new LinearGradientBrush(dark, darker, 90);
                brush.Freeze();
                _coverBackground = brush;
            }
        }

        foreach (var name in new[] { nameof(Cover), nameof(NoCover), nameof(CoverStretch), nameof(CoverBackground), nameof(Icon), nameof(HasIcon) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

internal sealed class ProfileRecord
{
    public string Name { get; set; } = "";
    public string PasswordHash { get; set; } = "";
}

/// <summary>Профили: имя + хеш пароля.</summary>
internal static class ProfileStore
{
    private static string FilePath => System.IO.Path.Combine(LauncherSettings.DataDir, "profiles.json");

    public static List<ProfileRecord> Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<List<ProfileRecord>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch
        {
            // повреждённый файл
        }
        return new();
    }

    public static void Save(List<ProfileRecord> profiles)
    {
        Directory.CreateDirectory(LauncherSettings.DataDir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(profiles, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

/// <summary>Библиотека игр одного профиля: список, сохранение, запуск, импорт из Steam.</summary>
public sealed class GameLibrary
{
    public ObservableCollection<GameEntry> Games { get; } = new();
    public string ProfileName { get; }
    public bool IsGuest => ProfileName == "Guest";

    private string GamesFile => System.IO.Path.Combine(
        LauncherSettings.DataDir, "games_" + Regex.Replace(ProfileName, @"[^a-zA-Z0-9_-]", "_") + ".json");

    public GameLibrary(string profileName)
    {
        ProfileName = profileName;
        Load();
    }

    private void Load()
    {
        try
        {
            if (File.Exists(GamesFile))
            {
                var list = JsonSerializer.Deserialize<List<GameEntry>>(File.ReadAllText(GamesFile)) ?? new();
                // Служебные пакеты Steam (Runtime, Proton, Redistributables) — не игры, их в библиотеке быть не должно
                foreach (var game in list.Where(g => !(g.Source == "Steam" && IsSteamTool(g.Name, g.AppId)))) Games.Add(game);
            }
        }
        catch
        {
            // повреждённый файл — библиотека начнётся пустой
        }
    }

    /// <summary>Сохраняет библиотеку. Возвращает текст ошибки или null.</summary>
    public string? Save()
    {
        if (IsGuest) return null;
        try
        {
            Directory.CreateDirectory(LauncherSettings.DataDir);
            File.WriteAllText(GamesFile, JsonSerializer.Serialize(Games.ToList(), new JsonSerializerOptions { WriteIndented = true }));
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Игры, которые нужно показать: фильтр по избранному и поиску, избранные первыми.</summary>
    public List<GameEntry> Query(bool favoritesOnly, string? filter = null) =>
        Games.Where(g => (!favoritesOnly || g.Favorite) &&
                         (string.IsNullOrWhiteSpace(filter) || g.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(g => g.Favorite)
            .ThenBy(g => g.Name)
            .ToList();

    /// <summary>Запускает игру. Возвращает текст ошибки или null при успехе.</summary>
    public string? Launch(GameEntry game)
    {
        if (App.Settings.BoostAuto) _ = GameBoost.ApplyAsync();

        // Если для игры есть игровой профиль — запускаем через него (смена экрана, аргументы, виджеты)
        var profile = GameProfileService.Instance.FindFor(game);
        if (profile != null)
        {
            var profileError = GameProfileService.Instance.Launch(profile);
            if (profileError == null) MarkLaunched(game);
            return profileError;
        }

        try
        {
            if (game.Path.StartsWith("steam://", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo(game.Path) { UseShellExecute = true });
                MarkLaunched(game);
                return null;
            }
            if (!File.Exists(game.Path))
                return "Файл не найден. Удали запись и добавь игру заново.";

            Process.Start(new ProcessStartInfo(game.Path)
            {
                UseShellExecute = true,
                WorkingDirectory = System.IO.Path.GetDirectoryName(game.Path) ?? Environment.CurrentDirectory
            });
            MarkLaunched(game);
            return null;
        }
        catch (Exception ex)
        {
            return "Не удалось запустить игру: " + ex.Message;
        }
    }

    private void MarkLaunched(GameEntry game)
    {
        game.LastPlayedUtc = DateTime.UtcNow;
        game.NotifyPlayChanged();
        Save();
        LaunchedGame?.Invoke(game);
    }

    /// <summary>Игру только что запустили из лаунчера.</summary>
    public event Action<GameEntry>? LaunchedGame;

    // ---------- Импорт из Steam ----------

    public static (List<GameEntry> Games, int Found) ScanSteamLibraries()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? steamRoot = null;
        try { steamRoot = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string; }
        catch { /* реестр недоступен */ }
        if (!string.IsNullOrWhiteSpace(steamRoot)) roots.Add(steamRoot.Replace('/', '\\'));

        var defaultSteam = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        if (Directory.Exists(defaultSteam)) roots.Add(defaultSteam);

        foreach (var root in roots.ToArray())
        {
            var vdf = System.IO.Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            try
            {
                var content = File.ReadAllText(vdf);
                foreach (Match m in Regex.Matches(content, "\"path\"\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase))
                    roots.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
            }
            catch { /* пропускаем нечитаемый файл */ }
        }

        var games = new List<GameEntry>();
        int found = 0;
        foreach (var root in roots.ToArray())
        {
            var apps = System.IO.Path.Combine(root, "steamapps");
            if (!Directory.Exists(apps)) continue;

            string[] manifests;
            try { manifests = Directory.EnumerateFiles(apps, "appmanifest_*.acf").ToArray(); }
            catch { continue; }

            foreach (var manifest in manifests)
            {
                try
                {
                    var text = File.ReadAllText(manifest);
                    var name = ReadVdfValue(text, "name");
                    var appId = ReadVdfValue(text, "appid");
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(appId)) continue;
                    if (IsSteamTool(name, appId)) continue;

                    found++;
                    games.Add(new GameEntry
                    {
                        Name = name,
                        Path = "steam://rungameid/" + appId,
                        Source = "Steam",
                        AppId = appId,
                        CoverUrl = $"https://cdn.akamai.steamstatic.com/steam/apps/{appId}/library_600x900.jpg"
                    });
                }
                catch { /* пропускаем битый манифест */ }
            }
        }
        return (games, found);
    }

    private static readonly HashSet<string> SteamToolIds = new()
    {
        "228980",  // Steamworks Common Redistributables
        "1070560", // Steam Linux Runtime 1.0 (scout)
        "1391110", // Steam Linux Runtime 2.0 (soldier)
        "1628350", // Steam Linux Runtime 3.0 (sniper)
        "250820",  // SteamVR
        "1493710", // Proton Experimental
        "2180100"  // Proton Hotfix
    };

    private static readonly string[] SteamToolNames =
    {
        "Steam Linux Runtime", "Steamworks Common", "Proton ", "Proton-", "Steam Controller Configs",
        "Steam Client", "Steamworks Shared", "SteamVR", "Source SDK Base", "Redistributable"
    };

    /// <summary>Это служебный пакет Steam, а не игра.</summary>
    public static bool IsSteamTool(string name, string appId)
    {
        if (SteamToolIds.Contains(appId)) return true;
        foreach (var part in SteamToolNames)
            if (name.StartsWith(part, StringComparison.OrdinalIgnoreCase) ||
                (part == "Redistributable" && name.Contains(part, StringComparison.OrdinalIgnoreCase))) return true;
        return false;
    }

    private static string ReadVdfValue(string text, string key)
    {
        var m = Regex.Match(text, "\"" + Regex.Escape(key) + "\"\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : "";
    }
}
