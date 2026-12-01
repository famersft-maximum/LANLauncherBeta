using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace LANLauncher;

/// <summary>Оверлей-плеер: обложка, трек, перемотка и переключение треков в любом плеере. Не забирает фокус у игры.</summary>
public partial class PlayerOverlayWindow : Window, IOverlay
{
    private readonly DispatcherTimer _topTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    public event Action? Moved;
    public event Action? LayoutChanged;

    public PlayerOverlayWindow()
    {
        InitializeComponent();
        _topTimer.Tick += (_, _) => OverlayNative.KeepOnTop(this);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        OverlayNative.Prepare(this, clickThrough: false); // кнопки нажимаются, но фокус у игры не отбирается
        _topTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _topTimer.Stop();
        base.OnClosed(e);
    }

    public void ApplyAppearance(LauncherSettings settings)
    {
        var scale = Math.Clamp(settings.PlayerScale, 50, 220) / 100.0;
        Scale.ScaleX = scale;
        Scale.ScaleY = scale;
        Card.CornerRadius = new CornerRadius(Math.Clamp(settings.PlayerRadius, 0, 44));
    }

    /// <summary>Тянуть можно за любое место, кроме кнопок и ползунка.</summary>
    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;

        for (var node = e.OriginalSource as DependencyObject; node != null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is ButtonBase or SeekBar) return;
        }

        DragMove();
        Moved?.Invoke();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutChanged?.Invoke();
}
