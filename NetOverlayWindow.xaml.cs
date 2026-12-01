using System.Windows;
using System.Windows.Media;

namespace LANLauncher;

/// <summary>Оверлей «Сеть»: пинг, джиттер и потери пакетов. Клики проходят сквозь него.</summary>
public partial class NetOverlayWindow : Window, IOverlay
{
    private static readonly Brush Good = Frozen(0x72, 0xDF, 0x9A);
    private static readonly Brush Warn = Frozen(0xF2, 0xC1, 0x4E);
    private static readonly Brush Bad = Frozen(0xE9, 0x69, 0x6B);

    private readonly System.Windows.Threading.DispatcherTimer _topTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    public event Action? Moved { add { } remove { } }
    public event Action? LayoutChanged;

    public NetOverlayWindow()
    {
        InitializeComponent();
        _topTimer.Tick += (_, _) => OverlayNative.KeepOnTop(this);
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        OverlayNative.Prepare(this, clickThrough: true);
        _topTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _topTimer.Stop();
        base.OnClosed(e);
    }

    public void ApplyAppearance(LauncherSettings settings)
    {
        var scale = Math.Clamp(settings.NetScale, 50, 220) / 100.0;
        Scale.ScaleX = scale;
        Scale.ScaleY = scale;
        Card.CornerRadius = new CornerRadius(Math.Clamp(settings.NetRadius, 0, 40));
    }

    /// <summary>Вызывается из потока опроса сети.</summary>
    public void SetValues(NetSnapshot value) => Dispatcher.BeginInvoke(new Action(() =>
    {
        PingText.Text = value.PingMs is { } ping ? $"{ping:0} мс" : "—";
        JitterText.Text = value.JitterMs is { } jitter ? $"{jitter:0} мс" : "—";
        LossText.Text = $"{value.LossPercent:0}%";

        PingDot.Fill = value.PingMs switch
        {
            null => Bad,
            <= 60 => Good,
            <= 120 => Warn,
            _ => Bad
        };
    }));

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutChanged?.Invoke();
}
