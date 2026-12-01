using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using Microsoft.Win32;

namespace LANLauncher;

/// <summary>
/// Следит за геймпадом всё время, пока запущен лаунчер. Back + Start (кнопки «Вид» и «Меню») открывают игровое меню
/// поверх игры, как в Steam Big Picture.
/// </summary>
public sealed class GameOverlayService
{
    public static GameOverlayService Instance { get; } = new();

    private readonly GamepadPoller _pad = new();
    private GameOverlayWindow? _window;
    private bool _started;

    public bool IsOpen => _window?.IsOpen == true;

    private GameOverlayService()
    {
    }

    public void Start()
    {
        if (_started) return;
        _started = true;
        _pad.Pressed += OnPressed;
        _pad.Start();
    }

    private void OnPressed(PadButton button)
    {
        try
        {
            // Открыть и закрыть меню: зажать «Вид» (Back) и нажать «Меню» (Start)
            var chord = (button == PadButton.Start && _pad.IsDown(PadButton.Back)) ||
                        (button == PadButton.Back && _pad.IsDown(PadButton.Start));

            if (IsOpen)
            {
                if (chord) _window!.Dismiss();
                else _window!.HandleInput(button);
                return;
            }

            if (chord) Open();
        }
        catch (Exception ex)
        {
            Log.Error("GameOverlay", ex);
        }
    }

    public void Open()
    {
        _window ??= new GameOverlayWindow();
        _window.Open();
    }

    /// <summary>Показывает библиотеку (Big Picture или обычное окно лаунчера).</summary>
    public static void BringLauncher()
    {
        if (Application.Current?.MainWindow is MainWindow main) main.ShowFromOverlay();
    }
}

/// <summary>Закрывает запущенную игру: сначала вежливо, через 2,5 секунды принудительно.</summary>
internal static class GameCloser
{
    /// <summary>Возвращает false, если процесс игры найти не удалось.</summary>
    public static async Task<bool> CloseAsync(GameEntry? game, GameProfile? profile)
    {
        var processes = await Task.Run(() => FindProcesses(game, profile));
        if (processes.Count == 0) return false;

        foreach (var process in processes)
        {
            try { process.CloseMainWindow(); }
            catch { /* процесс уже закрылся */ }
        }

        await Task.Delay(2500);

        foreach (var process in processes)
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (Exception ex)
            {
                Log.Error("GameCloser.Kill", ex);
            }
            finally
            {
                process.Dispose();
            }
        }
        return true;
    }

    private static List<Process> FindProcesses(GameEntry? game, GameProfile? profile)
    {
        var result = new List<Process>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (profile != null && !string.IsNullOrWhiteSpace(profile.ProcessName))
            names.Add(profile.ProcessName.Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase));
        if (profile != null && profile.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            names.Add(Path.GetFileNameWithoutExtension(profile.Path));
        if (game != null && game.Source != "Steam" && game.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            names.Add(Path.GetFileNameWithoutExtension(game.Path));

        foreach (var name in names)
        {
            try { result.AddRange(Process.GetProcessesByName(name)); }
            catch { /* нет доступа */ }
        }
        if (result.Count > 0) return result;

        // Steam-игра без известного процесса: ищем процессы из папки игры
        var appId = game is { Source: "Steam" } ? game.AppId : profile != null ? GameProfileService.AppIdOf(profile) : "";
        var folder = string.IsNullOrWhiteSpace(appId) ? null : FindSteamInstallDir(appId);
        if (folder == null) return result;

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                var path = process.MainModule?.FileName;
                if (path != null && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) result.Add(process);
                else process.Dispose();
            }
            catch
            {
                process.Dispose(); // системные процессы без доступа
            }
        }
        return result;
    }

    private static string? FindSteamInstallDir(string appId)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string steamPath && steamPath.Length > 0)
                roots.Add(steamPath.Replace('/', '\\'));
        }
        catch { /* реестр недоступен */ }

        var defaultSteam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        if (Directory.Exists(defaultSteam)) roots.Add(defaultSteam);

        foreach (var root in roots.ToArray())
        {
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            try
            {
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase))
                    roots.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
            }
            catch { /* пропускаем */ }
        }

        foreach (var root in roots)
        {
            var manifest = Path.Combine(root, "steamapps", $"appmanifest_{appId}.acf");
            if (!File.Exists(manifest)) continue;
            try
            {
                var match = Regex.Match(File.ReadAllText(manifest), "\"installdir\"\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
                if (match.Success) return Path.Combine(root, "steamapps", "common", match.Groups[1].Value) + "\\";
            }
            catch { /* пропускаем */ }
        }
        return null;
    }
}
