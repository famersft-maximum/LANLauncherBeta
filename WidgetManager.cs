using System.Windows;

namespace LANLauncher;

public enum WidgetKind { Perf, Net, Session, Player, Crosshair }

/// <summary>Управляет оверлеями поверх экрана: создаёт и закрывает их по настройкам, держит позицию, масштаб и форму.</summary>
public sealed class WidgetManager
{
    public static WidgetManager Instance { get; } = new();

    public PerfMonitor Perf { get; } = new();
    public NetMonitor Net { get; } = new();

    private PerfOverlayWindow? _perfWindow;
    private NetOverlayWindow? _netWindow;
    private SessionOverlayWindow? _sessionWindow;
    private PlayerOverlayWindow? _playerWindow;
    private CrosshairWindow? _crosshairWindow;

    private bool _perfUnlocked;
    private string _netHost = "";

    private WidgetManager()
    {
        Perf.Updated += snapshot => _perfWindow?.SetValues(snapshot);
        Net.Updated += snapshot => _netWindow?.SetValues(snapshot);
    }

    /// <summary>Режим перемещения оверлея производительности (иначе клики проходят сквозь него).</summary>
    public bool PerfUnlocked
    {
        get => _perfUnlocked;
        set
        {
            _perfUnlocked = value;
            _perfWindow?.SetUnlocked(value);
        }
    }

    // ---------- Настройки по виду виджета ----------

    public bool IsEnabled(WidgetKind kind)
    {
        var s = App.Settings;
        return kind switch
        {
            WidgetKind.Perf => s.PerfEnabled,
            WidgetKind.Net => s.NetEnabled,
            WidgetKind.Session => s.SessionEnabled,
            WidgetKind.Player => s.PlayerWidgetEnabled,
            _ => s.CrosshairEnabled
        };
    }

    public void SetEnabled(WidgetKind kind, bool value)
    {
        var s = App.Settings;
        switch (kind)
        {
            case WidgetKind.Perf: s.PerfEnabled = value; break;
            case WidgetKind.Net: s.NetEnabled = value; break;
            case WidgetKind.Session: s.SessionEnabled = value; break;
            case WidgetKind.Player: s.PlayerWidgetEnabled = value; break;
            default: s.CrosshairEnabled = value; break;
        }
        s.Save();
        Apply();
    }

    public int GetScale(WidgetKind kind)
    {
        var s = App.Settings;
        return kind switch { WidgetKind.Perf => s.PerfScale, WidgetKind.Net => s.NetScale, WidgetKind.Session => s.SessionScale, _ => s.PlayerScale };
    }

    public void SetScale(WidgetKind kind, int value)
    {
        var s = App.Settings;
        switch (kind)
        {
            case WidgetKind.Perf: s.PerfScale = value; break;
            case WidgetKind.Net: s.NetScale = value; break;
            case WidgetKind.Session: s.SessionScale = value; break;
            default: s.PlayerScale = value; break;
        }
        Apply();
    }

    public int GetRadius(WidgetKind kind)
    {
        var s = App.Settings;
        return kind switch { WidgetKind.Perf => s.PerfRadius, WidgetKind.Net => s.NetRadius, WidgetKind.Session => s.SessionRadius, _ => s.PlayerRadius };
    }

    public void SetRadius(WidgetKind kind, int value)
    {
        var s = App.Settings;
        switch (kind)
        {
            case WidgetKind.Perf: s.PerfRadius = value; break;
            case WidgetKind.Net: s.NetRadius = value; break;
            case WidgetKind.Session: s.SessionRadius = value; break;
            default: s.PlayerRadius = value; break;
        }
        Apply();
    }

    /// <summary>Ставит оверлей в угол экрана и запоминает выбор.</summary>
    public void SetCorner(WidgetKind kind, string corner)
    {
        var s = App.Settings;
        switch (kind)
        {
            case WidgetKind.Perf: s.PerfCorner = corner; s.PerfLeft = s.PerfTop = null; break;
            case WidgetKind.Net: s.NetCorner = corner; s.NetLeft = s.NetTop = null; break;
            case WidgetKind.Session: s.SessionCorner = corner; s.SessionLeft = s.SessionTop = null; break;
            default: s.PlayerCorner = corner; s.PlayerLeft = s.PlayerTop = null; break;
        }
        s.Save();
        Reposition(kind);
    }

    // ---------- Создание окон ----------

    /// <summary>Приводит окна в соответствие с настройками.</summary>
    public void Apply()
    {
        var s = App.Settings;

        _perfWindow = Sync(WidgetKind.Perf, _perfWindow, () => new PerfOverlayWindow());
        if (_perfWindow != null)
        {
            _perfWindow.SetUnlocked(_perfUnlocked);
            Perf.Configure(s.PerfShowFps, s.PerfShowCpu, s.PerfShowGpu, s.PerfShowGpuTemp, s.PerfShowRam, s.PerfShowVram);
        }
        else
        {
            Perf.Stop();
            _perfUnlocked = false;
        }

        _netWindow = Sync(WidgetKind.Net, _netWindow, () => new NetOverlayWindow());
        if (_netWindow != null)
        {
            if (_netHost != s.NetHost)
            {
                _netHost = s.NetHost;
                Net.Start(s.NetHost);
            }
        }
        else
        {
            Net.Stop();
            _netHost = "";
        }

        _sessionWindow = Sync(WidgetKind.Session, _sessionWindow, () => new SessionOverlayWindow());
        _playerWindow = Sync(WidgetKind.Player, _playerWindow, () => new PlayerOverlayWindow());

        if (s.CrosshairEnabled)
        {
            if (_crosshairWindow == null)
            {
                _crosshairWindow = new CrosshairWindow();
                _crosshairWindow.Show();
            }
            _crosshairWindow.Apply(s);
        }
        else
        {
            _crosshairWindow?.Close();
            _crosshairWindow = null;
        }
    }

    private T? Sync<T>(WidgetKind kind, T? existing, Func<T> create) where T : Window, IOverlay
    {
        if (!IsEnabled(kind))
        {
            existing?.Close();
            return null;
        }

        if (existing == null)
        {
            var window = create();
            window.Moved += () => OnMoved(kind, window);
            window.LayoutChanged += () => Reposition(kind);
            window.Show();
            existing = window;
        }

        existing.ApplyAppearance(App.Settings);
        Reposition(kind);
        return existing;
    }

    private Window? WindowOf(WidgetKind kind) => kind switch
    {
        WidgetKind.Perf => _perfWindow,
        WidgetKind.Net => _netWindow,
        WidgetKind.Session => _sessionWindow,
        WidgetKind.Player => _playerWindow,
        _ => null
    };

    private void OnMoved(WidgetKind kind, Window window)
    {
        var s = App.Settings;
        switch (kind)
        {
            case WidgetKind.Perf: s.PerfLeft = window.Left; s.PerfTop = window.Top; break;
            case WidgetKind.Net: s.NetLeft = window.Left; s.NetTop = window.Top; break;
            case WidgetKind.Session: s.SessionLeft = window.Left; s.SessionTop = window.Top; break;
            default: s.PlayerLeft = window.Left; s.PlayerTop = window.Top; break;
        }
        s.Save();
    }

    private void Reposition(WidgetKind kind)
    {
        var window = WindowOf(kind);
        if (window == null) return;

        double width = window.ActualWidth, height = window.ActualHeight;
        if (width <= 0 || height <= 0) return;

        var s = App.Settings;
        double? savedLeft, savedTop;
        string corner;
        switch (kind)
        {
            case WidgetKind.Perf: savedLeft = s.PerfLeft; savedTop = s.PerfTop; corner = s.PerfCorner; break;
            case WidgetKind.Net: savedLeft = s.NetLeft; savedTop = s.NetTop; corner = s.NetCorner; break;
            case WidgetKind.Session: savedLeft = s.SessionLeft; savedTop = s.SessionTop; corner = s.SessionCorner; break;
            default: savedLeft = s.PlayerLeft; savedTop = s.PlayerTop; corner = s.PlayerCorner; break;
        }

        if (savedLeft.HasValue && savedTop.HasValue)
        {
            // Положение, выбранное перетаскиванием, не должно «уезжать» за экран
            var left = SystemParameters.VirtualScreenLeft;
            var top = SystemParameters.VirtualScreenTop;
            window.Left = Math.Clamp(savedLeft.Value, left, Math.Max(left, left + SystemParameters.VirtualScreenWidth - width));
            window.Top = Math.Clamp(savedTop.Value, top, Math.Max(top, top + SystemParameters.VirtualScreenHeight - height));
            return;
        }

        const double margin = 16;
        var area = SystemParameters.WorkArea;
        window.Left = corner.EndsWith("Left", StringComparison.Ordinal) ? area.Left + margin : area.Right - width - margin;
        window.Top = corner.StartsWith("Top", StringComparison.Ordinal) ? area.Top + margin : area.Bottom - height - margin;
    }

    public void Shutdown()
    {
        Perf.Stop();
        Net.Stop();
        _perfWindow?.Close();
        _netWindow?.Close();
        _sessionWindow?.Close();
        _playerWindow?.Close();
        _crosshairWindow?.Close();
        _perfWindow = null;
        _netWindow = null;
        _sessionWindow = null;
        _playerWindow = null;
        _crosshairWindow = null;
    }
}
