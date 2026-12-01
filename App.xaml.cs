using System.Windows;
using System.Windows.Media.Animation;

namespace LANLauncher;

public partial class App : Application
{
    public static LauncherSettings Settings { get; private set; } = new();

    static App()
    {
        // По умолчанию WPF анимирует не быстрее 60 кадров/с — на мониторах 120–240 Гц это выглядит «ступеньками».
        // Подгоняем частоту анимаций под монитор (но не выше 144, чтобы не грузить процессор зря).
        try
        {
            var rate = Math.Clamp(DisplayManager.CurrentRefreshRate, 60, 144);
            Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline), new FrameworkPropertyMetadata(rate));
        }
        catch (Exception ex)
        {
            Log.Error("FrameRate", ex);
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        HookErrorLogging();

        Settings = LauncherSettings.Load();
        ApplyFont();
        ApplyTheme();

        // Если лаунчер закрылся во время игры, экран мог остаться в «игровом» режиме
        GameProfileService.Instance.RecoverIfNeeded();

        NowPlayingService.Instance.Start();
        OpenSession();
    }

    /// <summary>Ошибки не должны молча ронять лаунчер или оставлять тёмный экран: пишем их в журнал.</summary>
    private void HookErrorLogging()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Необработанная ошибка", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Write("Критическая ошибка: " + args.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("Ошибка в фоновой задаче", args.Exception);
            args.SetObserved();
        };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        GameProfileService.Instance.Shutdown();
        PlayTracker.Instance.Flush();
        WidgetManager.Instance.Shutdown();
        NowPlayingService.Instance.Stop();
        base.OnExit(e);
    }

    /// <summary>Применяет схему и вариацию из настроек ко всему приложению.</summary>
    public static void ApplyTheme()
    {
        ThemeBuilder.Apply(Current.Resources,
            ThemeCatalog.FindScheme(Settings.Scheme),
            ThemeCatalog.FindVariation(Settings.Variation),
            Settings.Blur,
            Settings.Wallpaper != "Off");
    }

    /// <summary>Шрифт интерфейса: выбранный в настройках, запасной — Segoe UI.</summary>
    public static void ApplyFont()
    {
        var name = string.IsNullOrWhiteSpace(Settings.Font) ? "Segoe UI Variable Text" : Settings.Font;
        Current.Resources["AppFont"] = new System.Windows.Media.FontFamily(name + ", Segoe UI");
    }

    /// <summary>Показывает выбор профиля и открывает главное окно.</summary>
    private void OpenSession()
    {
        var gate = new ProfileGateWindow(Settings);
        if (gate.ShowDialog() != true)
        {
            Shutdown();
            return;
        }
        OpenMain(gate.SelectedProfile);
    }

    private void OpenMain(string profile)
    {
        var main = new MainWindow(profile);
        MainWindow = main;
        main.Closed += (_, _) =>
        {
            if (!_switching) Shutdown();
        };
        main.Show();
        GameOverlayService.Instance.Start();
        WidgetManager.Instance.Apply(); // виджеты поверх экрана — по сохранённым настройкам
    }

    private bool _switching;

    /// <summary>Смена профиля: показываем окно входа, при успехе заменяем главное окно.</summary>
    public void SwitchProfile(MainWindow current)
    {
        current.Hide();
        var gate = new ProfileGateWindow(Settings);
        if (gate.ShowDialog() == true)
        {
            _switching = true;
            current.Close();
            _switching = false;
            OpenMain(gate.SelectedProfile);
        }
        else
        {
            current.Show();
        }
    }
}
