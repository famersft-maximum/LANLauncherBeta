using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace LANLauncher;

/// <summary>Оверлей «Производительность»: FPS, CPU, GPU, температура GPU. Не забирает фокус у игры.</summary>
public partial class PerfOverlayWindow : Window, IOverlay
{
    private readonly DispatcherTimer _topTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _unlocked;

    /// <summary>Окно перетащили мышью (режим перемещения).</summary>
    public event Action? Moved;

    /// <summary>Размер окна изменился (масштаб, набор строк) — нужно пересчитать позицию у угла.</summary>
    public event Action? LayoutChanged;

    public PerfOverlayWindow()
    {
        InitializeComponent();
        _topTimer.Tick += (_, _) => OverlayNative.KeepOnTop(this);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        OverlayNative.Prepare(this, clickThrough: !_unlocked);
        _topTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _topTimer.Stop();
        base.OnClosed(e);
    }

    public void ApplyAppearance(LauncherSettings settings)
    {
        var scale = Math.Clamp(settings.PerfScale, 50, 220) / 100.0;
        Scale.ScaleX = scale;
        Scale.ScaleY = scale;
        Card.CornerRadius = new CornerRadius(Math.Clamp(settings.PerfRadius, 0, 40));

        FpsRow.Visibility = settings.PerfShowFps ? Visibility.Visible : Visibility.Collapsed;
        CpuRow.Visibility = settings.PerfShowCpu ? Visibility.Visible : Visibility.Collapsed;
        GpuRow.Visibility = settings.PerfShowGpu ? Visibility.Visible : Visibility.Collapsed;
        TempRow.Visibility = settings.PerfShowGpuTemp ? Visibility.Visible : Visibility.Collapsed;
        RamRow.Visibility = settings.PerfShowRam ? Visibility.Visible : Visibility.Collapsed;
        VramRow.Visibility = settings.PerfShowVram ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetValues(PerfSnapshot value)
    {
        FpsText.Text = value.Fps is { } fps ? Math.Round(fps).ToString("0") : "—";
        CpuText.Text = value.Cpu is { } cpu ? $"{cpu:0}%" : "—";
        GpuText.Text = value.Gpu is { } gpu ? $"{gpu:0}%" : "—";
        TempText.Text = value.GpuTemp is { } temp ? $"{temp:0}°C" : "—";
        RamText.Text = value.RamUsedGb is { } ram ? $"{ram:0.0} ГБ" : "—";
        VramText.Text = value.VramUsedGb is { } vram ? $"{vram:0.0} ГБ" : "—";
    }

    /// <summary>В режиме перемещения окно ловит мышь, и его можно перетащить; иначе клики проходят сквозь него.</summary>
    public void SetUnlocked(bool unlocked)
    {
        _unlocked = unlocked;
        OverlayNative.SetClickThrough(this, !unlocked);
        Card.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, unlocked ? "Accent" : "EdgeStrong");
        Card.BorderThickness = new Thickness(unlocked ? 2 : 1);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_unlocked || e.ButtonState != MouseButtonState.Pressed) return;
        DragMove();
        Moved?.Invoke();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutChanged?.Invoke();
}
