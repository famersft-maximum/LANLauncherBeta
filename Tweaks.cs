using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace LANLauncher;

public enum TweakRisk { Safe, Medium, High }

/// <summary>Одна оптимизация: что выполнить в командной строке и как вернуть обратно.</summary>
public sealed record Tweak(
    string Id,
    string Group,
    string Title,
    string Description,
    TweakRisk Risk,
    bool NeedsAdmin,
    string[] Apply,
    string[]? Revert,
    bool Recommended = false,
    bool NeedsReboot = false);

public static class TweakCatalog
{
    private static string RegAdd(string key, string name, string type, string value) =>
        $"reg add \"{key}\" /v {name} /t {type} /d {value} /f";

    private static string RegDelete(string key, string name) => $"reg delete \"{key}\" /v {name} /f";

    private const string Explorer = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer";
    private const string GameConfig = @"HKCU\System\GameConfigStore";
    private const string Mouse = @"HKCU\Control Panel\Mouse";
    private const string Multimedia = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string Delivery = @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

    private const string Clean = "powershell -NoProfile -Command ";

    private const string StartupKey = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private static string StartupOff(string name) => $"reg add \"{StartupKey}\" /v \"{name}\" /t REG_BINARY /d 030000000000000000000000 /f";

    private static string StartupOn(string name) => $"reg add \"{StartupKey}\" /v \"{name}\" /t REG_BINARY /d 020000000000000000000000 /f";


    public static readonly IReadOnlyList<Tweak> All = new List<Tweak>
    {
        // ----- Питание -----
        new("power_high", "Питание", "План питания «Высокая производительность»", "Процессор не снижает частоту в простое. Может немного повысить нагрев и расход энергии.",
            TweakRisk.Safe, false,
            new[] { "powercfg -setactive 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" },
            new[] { "powercfg -setactive 381b4222-f694-41f0-9685-ff5bb260df2e" }, Recommended: true),
        new("usb_suspend", "Питание", "Не усыплять USB-устройства", "Мышь и клавиатура не «засыпают» и не теряют отклик.",
            TweakRisk.Safe, false,
            new[] { "powercfg -setacvalueindex SCHEME_CURRENT 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226 0", "powercfg -setactive SCHEME_CURRENT" },
            new[] { "powercfg -setacvalueindex SCHEME_CURRENT 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226 1", "powercfg -setactive SCHEME_CURRENT" }, Recommended: true),
        new("hibernate_off", "Питание", "Отключить гибернацию", "Освобождает на диске несколько гигабайт (размер файла hiberfil.sys).",
            TweakRisk.Safe, true,
            new[] { "powercfg -h off" }, new[] { "powercfg -h on" }),
        new("fast_startup_off", "Питание", "Отключить «быстрый запуск»", "Выключение станет полным, драйверы и службы будут загружаться заново. Лечит странные баги после выключения.",
            TweakRisk.Safe, true,
            new[] { RegAdd(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", "REG_DWORD", "0") },
            new[] { RegAdd(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", "REG_DWORD", "1") }),

        // ----- Игры и графика -----
        new("gamedvr_off", "Игры и графика", "Отключить фоновую запись игр (Game DVR)", "Windows перестаёт записывать игру в фоне — меньше нагрузки и просадок FPS.",
            TweakRisk.Safe, false,
            new[] { RegAdd(GameConfig, "GameDVR_Enabled", "REG_DWORD", "0"), RegAdd(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", "REG_DWORD", "0") },
            new[] { RegAdd(GameConfig, "GameDVR_Enabled", "REG_DWORD", "1"), RegAdd(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", "REG_DWORD", "1") }, Recommended: true),
        new("gamemode_on", "Игры и графика", "Включить игровой режим Windows", "Windows даёт игре приоритет над фоновыми задачами.",
            TweakRisk.Safe, false,
            new[] { RegAdd(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled", "REG_DWORD", "1"), RegAdd(@"HKCU\Software\Microsoft\GameBar", "AllowAutoGameMode", "REG_DWORD", "1") },
            new[] { RegAdd(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled", "REG_DWORD", "0") }, Recommended: true),
        new("fso_off", "Игры и графика", "Отключить оптимизацию полного экрана", "Игры используют настоящий полный экран без «обёртки» Windows. Меньше задержка ввода.",
            TweakRisk.Safe, false,
            new[] { RegAdd(GameConfig, "GameDVR_FSEBehaviorMode", "REG_DWORD", "2"), RegAdd(GameConfig, "GameDVR_HonorUserFSEBehaviorMode", "REG_DWORD", "1"), RegAdd(GameConfig, "GameDVR_FSEBehavior", "REG_DWORD", "2"), RegAdd(GameConfig, "GameDVR_DXGIHonorFSEWindowsCompatible", "REG_DWORD", "1") },
            new[] { RegDelete(GameConfig, "GameDVR_FSEBehaviorMode"), RegDelete(GameConfig, "GameDVR_HonorUserFSEBehaviorMode"), RegDelete(GameConfig, "GameDVR_FSEBehavior"), RegDelete(GameConfig, "GameDVR_DXGIHonorFSEWindowsCompatible") }),
        new("mmcss", "Игры и графика", "Приоритет игр в планировщике", "Убирает ограничение сети для мультимедиа и отдаёт больше времени процессора играм.",
            TweakRisk.Safe, true,
            new[] { RegAdd(Multimedia, "NetworkThrottlingIndex", "REG_DWORD", "4294967295"), RegAdd(Multimedia, "SystemResponsiveness", "REG_DWORD", "0") },
            new[] { RegAdd(Multimedia, "NetworkThrottlingIndex", "REG_DWORD", "10"), RegAdd(Multimedia, "SystemResponsiveness", "REG_DWORD", "20") }),

        // ----- Ввод -----
        new("mouse_accel", "Ввод", "Отключить ускорение мыши", "Курсор двигается ровно за рукой. Вступит в силу после перезахода в Windows.",
            TweakRisk.Safe, false,
            new[] { RegAdd(Mouse, "MouseSpeed", "REG_SZ", "0"), RegAdd(Mouse, "MouseThreshold1", "REG_SZ", "0"), RegAdd(Mouse, "MouseThreshold2", "REG_SZ", "0") },
            new[] { RegAdd(Mouse, "MouseSpeed", "REG_SZ", "1"), RegAdd(Mouse, "MouseThreshold1", "REG_SZ", "6"), RegAdd(Mouse, "MouseThreshold2", "REG_SZ", "10") }, Recommended: true),
        new("sticky_keys", "Ввод", "Отключить окна залипания клавиш", "Больше не выскакивает окно после пяти нажатий Shift посреди игры.",
            TweakRisk.Safe, false,
            new[] { RegAdd(@"HKCU\Control Panel\Accessibility\StickyKeys", "Flags", "REG_SZ", "506"), RegAdd(@"HKCU\Control Panel\Accessibility\ToggleKeys", "Flags", "REG_SZ", "58"), RegAdd(@"HKCU\Control Panel\Accessibility\Keyboard Response", "Flags", "REG_SZ", "122") },
            new[] { RegAdd(@"HKCU\Control Panel\Accessibility\StickyKeys", "Flags", "REG_SZ", "510"), RegAdd(@"HKCU\Control Panel\Accessibility\ToggleKeys", "Flags", "REG_SZ", "62"), RegAdd(@"HKCU\Control Panel\Accessibility\Keyboard Response", "Flags", "REG_SZ", "126") }, Recommended: true),

        // ----- Вид и анимации -----
        new("visualfx", "Вид и анимации", "Режим «Наилучшее быстродействие»", "Отключает часть визуальных эффектов Windows.",
            TweakRisk.Safe, false,
            new[] { RegAdd(Explorer + @"\VisualEffects", "VisualFXSetting", "REG_DWORD", "2") },
            new[] { RegAdd(Explorer + @"\VisualEffects", "VisualFXSetting", "REG_DWORD", "0") }),
        new("transparency_off", "Вид и анимации", "Отключить прозрачность окон", "Меньше нагрузка на видеокарту, особенно на слабых ПК.",
            TweakRisk.Safe, false,
            new[] { RegAdd(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", "REG_DWORD", "0") },
            new[] { RegAdd(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", "REG_DWORD", "1") }),
        new("animations_off", "Вид и анимации", "Отключить анимации окон и панели задач", "Окна сворачиваются мгновенно.",
            TweakRisk.Safe, false,
            new[] { RegAdd(@"HKCU\Control Panel\Desktop\WindowMetrics", "MinAnimate", "REG_SZ", "0"), RegAdd(Explorer + @"\Advanced", "TaskbarAnimations", "REG_DWORD", "0") },
            new[] { RegAdd(@"HKCU\Control Panel\Desktop\WindowMetrics", "MinAnimate", "REG_SZ", "1"), RegAdd(Explorer + @"\Advanced", "TaskbarAnimations", "REG_DWORD", "1") }),
        new("menu_delay", "Вид и анимации", "Меню без задержки", "Контекстные меню открываются сразу.",
            TweakRisk.Safe, false,
            new[] { RegAdd(@"HKCU\Control Panel\Desktop", "MenuShowDelay", "REG_SZ", "0") },
            new[] { RegAdd(@"HKCU\Control Panel\Desktop", "MenuShowDelay", "REG_SZ", "400") }),
        new("startup_delay", "Вид и анимации", "Убрать задержку автозагрузки", "Программы из автозагрузки стартуют без паузы после входа.",
            TweakRisk.Safe, false,
            new[] { RegAdd(Explorer + @"\Serialize", "StartupDelayInMSec", "REG_DWORD", "0") },
            new[] { RegDelete(Explorer + @"\Serialize", "StartupDelayInMSec") }),

        // ----- Фон и службы -----
        new("bg_apps", "Фон и службы", "Запретить фоновую работу приложений", "Магазинные приложения не работают в фоне и не едят память.",
            TweakRisk.Safe, false,
            new[] { RegAdd(@"HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", "REG_DWORD", "1") },
            new[] { RegAdd(@"HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", "REG_DWORD", "0") }, Recommended: true),
        new("tips_off", "Фон и службы", "Отключить рекомендации и рекламу Windows", "Убирает предложения в меню «Пуск», на экране блокировки и в уведомлениях.",
            TweakRisk.Safe, false,
            new[] { RegAdd(Delivery, "SubscribedContent-338388Enabled", "REG_DWORD", "0"), RegAdd(Delivery, "SubscribedContent-338389Enabled", "REG_DWORD", "0"), RegAdd(Delivery, "SystemPaneSuggestionsEnabled", "REG_DWORD", "0"), RegAdd(Delivery, "SilentInstalledAppsEnabled", "REG_DWORD", "0"), RegAdd(Delivery, "RotatingLockScreenOverlayEnabled", "REG_DWORD", "0") },
            new[] { RegAdd(Delivery, "SubscribedContent-338388Enabled", "REG_DWORD", "1"), RegAdd(Delivery, "SubscribedContent-338389Enabled", "REG_DWORD", "1"), RegAdd(Delivery, "SystemPaneSuggestionsEnabled", "REG_DWORD", "1"), RegAdd(Delivery, "SilentInstalledAppsEnabled", "REG_DWORD", "1"), RegAdd(Delivery, "RotatingLockScreenOverlayEnabled", "REG_DWORD", "1") }, Recommended: true),
        new("telemetry_off", "Фон и службы", "Минимальная телеметрия", "Windows отправляет в Microsoft меньше данных о твоём ПК.",
            TweakRisk.Safe, true,
            new[] { RegAdd(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", "REG_DWORD", "0") },
            new[] { RegDelete(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry") }),
        new("diagtrack_off", "Фон и службы", "Остановить службу телеметрии (DiagTrack)", "Фоновая служба сбора данных больше не работает.",
            TweakRisk.Safe, true,
            new[] { "sc stop DiagTrack", "sc config DiagTrack start= disabled" },
            new[] { "sc config DiagTrack start= auto", "sc start DiagTrack" }),
        new("delivery_opt", "Фон и службы", "Не раздавать обновления другим ПК", "Windows не использует твой интернет для раздачи обновлений.",
            TweakRisk.Safe, true,
            new[] { RegAdd(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Config", "DODownloadMode", "REG_DWORD", "0") },
            new[] { RegAdd(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Config", "DODownloadMode", "REG_DWORD", "1") }),


        // ----- Диск -----
        new("trim_on", "Диск", "Включить TRIM для SSD", "Windows сообщает SSD, какие блоки свободны: диск дольше остаётся быстрым. Разовое действие.",
            TweakRisk.Safe, true, new[] { "fsutil behavior set DisableDeleteNotify 0" }, null, Recommended: true),
        new("lastaccess_off", "Диск", "Не записывать время последнего доступа к файлам", "Меньше лишних записей на диск при каждом открытии файла. Одна из самых популярных настроек.",
            TweakRisk.Safe, true,
            new[] { "fsutil behavior set disablelastaccess 1" },
            new[] { "fsutil behavior set disablelastaccess 2" }, Recommended: true),

        // ----- Сеть -----
        new("nagle_off", "Сеть", "Минимальная задержка сети (отключить алгоритм Нейгла)", "Пакеты уходят сразу, без ожидания. Меньше пинг в онлайн-играх.",
            TweakRisk.Safe, true,
            new[] { Clean + @"""Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces' | ForEach-Object { New-ItemProperty -Path $_.PSPath -Name TcpAckFrequency -Value 1 -PropertyType DWord -Force | Out-Null; New-ItemProperty -Path $_.PSPath -Name TCPNoDelay -Value 1 -PropertyType DWord -Force | Out-Null }""" },
            new[] { Clean + @"""Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces' | ForEach-Object { Remove-ItemProperty -Path $_.PSPath -Name TcpAckFrequency,TCPNoDelay -ErrorAction SilentlyContinue }""" }, Recommended: true),
        new("winsock_reset", "Сеть", "Сбросить сетевой стек (Winsock и IP)", "Разовое действие: лечит «странные» проблемы с интернетом и пингом. Нужна перезагрузка.",
            TweakRisk.Safe, true, new[] { "netsh winsock reset", "netsh int ip reset" }, null, NeedsReboot: true),

        // ----- Автозагрузка -----
        new("startup_apps", "Автозагрузка", "Не запускать OneDrive, Teams и Spotify вместе с Windows", "Компьютер включается быстрее, а в фоне остаётся меньше программ. Запустить их можно вручную в любой момент.",
            TweakRisk.Safe, false,
            new[] { StartupOff("OneDrive"), StartupOff("com.squirrel.Teams.Teams"), StartupOff("Spotify") },
            new[] { StartupOn("OneDrive"), StartupOn("com.squirrel.Teams.Teams"), StartupOn("Spotify") }, Recommended: true),
        new("edge_boost", "Автозагрузка", "Edge не работает в фоне", "Браузер не запускается заранее и не висит в памяти после закрытия.",
            TweakRisk.Safe, true,
            new[] { RegAdd(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", "REG_DWORD", "0"), RegAdd(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", "REG_DWORD", "0") },
            new[] { RegDelete(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled"), RegDelete(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled") }),
        new("web_search_off", "Автозагрузка", "Убрать веб-поиск из меню «Пуск»", "Поиск в «Пуске» ищет только на ПК и не ждёт ответа из интернета.",
            TweakRisk.Safe, false,
            new[] { RegAdd(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", "REG_DWORD", "1") },
            new[] { RegDelete(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions") }, Recommended: true),
        new("widgets_off", "Автозагрузка", "Отключить «Новости и интересы» (виджеты)", "Убирает фоновый процесс виджетов на панели задач.",
            TweakRisk.Safe, true,
            new[] { RegAdd(@"HKLM\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", "REG_DWORD", "0") },
            new[] { RegDelete(@"HKLM\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests") }),
        new("copilot_off", "Автозагрузка", "Отключить Copilot", "Windows не загружает помощника в фоне.",
            TweakRisk.Safe, false,
            new[] { RegAdd(@"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", "REG_DWORD", "1") },
            new[] { RegDelete(@"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot") }),

        // ----- Очистка (разовые действия) -----
        new("dns_flush", "Очистка", "Сбросить кэш DNS", "Разовое действие. Решает проблемы с подключением к сайтам и серверам.",
            TweakRisk.Safe, false, new[] { "ipconfig /flushdns" }, null, Recommended: true),
        new("clean_user_temp", "Очистка", "Удалить временные файлы пользователя", "Разовое действие. Файлы, занятые программами, пропускаются.",
            TweakRisk.Safe, false,
            new[] { Clean + "\"Get-ChildItem -LiteralPath $env:TEMP -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue\"" }, null, Recommended: true),
        new("clean_win_temp", "Очистка", "Удалить временные файлы Windows", "Разовое действие. Папка C:\\Windows\\Temp.",
            TweakRisk.Safe, true,
            new[] { Clean + "\"Get-ChildItem -LiteralPath $env:SystemRoot\\Temp -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue\"" }, null),
        new("clean_shaders", "Очистка", "Очистить кэш шейдеров (DirectX, NVIDIA, AMD)", "Разовое действие. Лечит микрофризы и артефакты после обновления драйвера. Кэш пересоздаётся сам.",
            TweakRisk.Safe, false,
            new[] { Clean + @"""foreach ($p in @('D3DSCache','NVIDIA\\DXCache','NVIDIA\\GLCache','AMD\\DxCache')) { Remove-Item (Join-Path $env:LOCALAPPDATA $p) -Recurse -Force -ErrorAction SilentlyContinue }""" }, null, Recommended: true),
        new("clean_update", "Очистка", "Очистить кэш обновлений Windows", "Разовое действие. Освобождает гигабайты после установки обновлений.",
            TweakRisk.Safe, true,
            new[] { Clean + @"""Stop-Service wuauserv,bits -Force -ErrorAction SilentlyContinue; Remove-Item (Join-Path $env:SystemRoot 'SoftwareDistribution\\Download\\*') -Recurse -Force -ErrorAction SilentlyContinue; Start-Service bits,wuauserv -ErrorAction SilentlyContinue""" }, null),
        new("clean_dumps", "Очистка", "Удалить дампы и отчёты об ошибках", "Разовое действие. Файлы после сбоев Windows и программ.",
            TweakRisk.Safe, true,
            new[] { Clean + @"""Remove-Item $env:SystemRoot\\Minidump\\*,$env:ProgramData\\Microsoft\\Windows\\WER\\ReportQueue\\*,$env:ProgramData\\Microsoft\\Windows\\WER\\ReportArchive\\* -Recurse -Force -ErrorAction SilentlyContinue""" }, null),
        new("clean_thumbs", "Очистка", "Очистить кэш значков и миниатюр", "Разовое действие. Windows пересоздаст кэш сама.",
            TweakRisk.Safe, false,
            new[] { Clean + "\"Remove-Item \\\"$env:LOCALAPPDATA\\Microsoft\\Windows\\Explorer\\thumbcache_*.db\\\" -Force -ErrorAction SilentlyContinue\"" }, null),
    };
}

public sealed record TweakResult(Tweak Tweak, bool Success, string Message);

/// <summary>Выполняет оптимизации через командную строку и помнит, какие из них уже применены.</summary>
public static class TweakRunner
{
    private static string StateFile => Path.Combine(LauncherSettings.DataDir, "tweaks_applied.json");

    public static HashSet<string> LoadApplied()
    {
        try
        {
            if (File.Exists(StateFile))
                return JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(StateFile)) ?? new();
        }
        catch (Exception ex)
        {
            Log.Error("Tweaks.Load", ex);
        }
        return new();
    }

    private static void SaveApplied(HashSet<string> applied)
    {
        try
        {
            Directory.CreateDirectory(LauncherSettings.DataDir);
            File.WriteAllText(StateFile, JsonSerializer.Serialize(applied));
        }
        catch (Exception ex)
        {
            Log.Error("Tweaks.Save", ex);
        }
    }

    /// <summary>Точка восстановления Windows перед изменениями (если включена защита системы).</summary>
    public static Task<bool> CreateRestorePointAsync() => Task.Run(() =>
        RunCommand("powershell -NoProfile -Command \"Checkpoint-Computer -Description 'LANLauncher: перед оптимизацией' -RestorePointType MODIFY_SETTINGS\"", out _) == 0);

    public static Task<List<TweakResult>> RunAsync(IEnumerable<Tweak> tweaks, bool revert, Action<string>? progress = null) => Task.Run(() =>
    {
        var results = new List<TweakResult>();
        var applied = LoadApplied();

        foreach (var tweak in tweaks)
        {
            var commands = revert ? tweak.Revert : tweak.Apply;
            if (commands == null) continue;

            progress?.Invoke((revert ? "Откатываю: " : "Применяю: ") + tweak.Title);

            if (tweak.NeedsAdmin && !PerfMonitor.IsElevated)
            {
                results.Add(new TweakResult(tweak, false, "нужны права администратора"));
                continue;
            }

            var failed = false;
            var message = "";
            foreach (var command in commands)
            {
                var code = RunCommand(command, out var output);
                if (code != 0)
                {
                    failed = true;
                    message = string.IsNullOrWhiteSpace(output) ? $"код ошибки {code}" : output.Trim().Split('\n')[0].Trim();
                    Log.Write($"Tweak {tweak.Id}: «{command}» → {code}: {output}");
                }
            }

            results.Add(new TweakResult(tweak, !failed, failed ? message : "готово"));

            if (!failed && tweak.Revert != null)
            {
                if (revert) applied.Remove(tweak.Id);
                else applied.Add(tweak.Id);
            }
        }

        SaveApplied(applied);
        return results;
    });

    private static int RunCommand(string command, out string output)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("cmd.exe", "/c " + command)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (process == null)
            {
                output = "не удалось запустить cmd";
                return -1;
            }

            var text = new StringBuilder();
            process.OutputDataReceived += (_, e) => { if (e.Data != null) text.AppendLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data != null) text.AppendLine(e.Data); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            if (!process.WaitForExit(60000))
            {
                try { process.Kill(true); } catch { /* уже завершился */ }
                output = "команда выполнялась слишком долго";
                return -2;
            }
            process.WaitForExit();

            output = text.ToString();
            return process.ExitCode;
        }
        catch (Exception ex)
        {
            output = ex.Message;
            return -1;
        }
    }
}
