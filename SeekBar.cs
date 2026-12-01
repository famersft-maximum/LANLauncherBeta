using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace LANLauncher;

/// <summary>
/// Ползунок времени. Нарисован вручную: при перетаскивании не принимает обновления «снаружи»
/// (поэтому не дёргается), а перемотка отправляется один раз — когда пользователь отпустил мышь.
/// </summary>
public sealed class SeekBar : FrameworkElement
{
    public static readonly DependencyProperty IsInteractiveProperty = DependencyProperty.Register(
        nameof(IsInteractive), typeof(bool), typeof(SeekBar),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, OnInteractiveChanged));

    public static readonly DependencyProperty TrackThicknessProperty = DependencyProperty.Register(
        nameof(TrackThickness), typeof(double), typeof(SeekBar),
        new FrameworkPropertyMetadata(6.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private double _progress;
    private bool _dragging;
    private bool _hover;

    public SeekBar()
    {
        Height = 18;
        Focusable = false;
        Cursor = Cursors.Hand;
    }

    public bool IsInteractive
    {
        get => (bool)GetValue(IsInteractiveProperty);
        set => SetValue(IsInteractiveProperty, value);
    }

    public double TrackThickness
    {
        get => (double)GetValue(TrackThicknessProperty);
        set => SetValue(TrackThicknessProperty, value);
    }

    public bool IsDragging => _dragging;

    /// <summary>Положение от 0 до 1. Во время перетаскивания игнорируется.</summary>
    public double Progress
    {
        get => _progress;
        set
        {
            if (_dragging) return;
            value = Math.Clamp(double.IsNaN(value) ? 0 : value, 0, 1);
            if (Math.Abs(_progress - value) < 0.0002) return;
            _progress = value;
            InvalidateVisual();
        }
    }

    /// <summary>Пока тянут ползунок (значение 0..1).</summary>
    public event Action<double>? Scrubbing;

    /// <summary>Пользователь отпустил ползунок (значение 0..1).</summary>
    public event Action<double>? Scrubbed;

    private static void OnInteractiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SeekBar)d).Cursor = (bool)e.NewValue ? Cursors.Hand : null;

    private double Padding => IsInteractive ? 7 : 0;

    private void UpdateFromMouse(MouseEventArgs e)
    {
        var x = e.GetPosition(this).X;
        var width = Math.Max(1, ActualWidth - Padding * 2);
        _progress = Math.Clamp((x - Padding) / width, 0, 1);
        InvalidateVisual();
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsInteractive) return;

        _dragging = true;
        CaptureMouse();
        UpdateFromMouse(e);
        Scrubbing?.Invoke(_progress);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging) return;
        UpdateFromMouse(e);
        Scrubbing?.Invoke(_progress);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging) return;

        _dragging = false; // сначала флаг, потом отпускаем мышь
        ReleaseMouseCapture();
        UpdateFromMouse(e);
        Scrubbed?.Invoke(_progress);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging)
        {
            _dragging = false; // захват потерян (например, Alt+Tab) — перемотку не отправляем
            InvalidateVisual();
        }
    }

    private static Brush WithAlpha(Brush? brush, byte alpha, Color fallback)
    {
        var color = brush is SolidColorBrush solid ? solid.Color : fallback;
        var result = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        result.Freeze();
        return result;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // чтобы ловить мышь по всей высоте
        if (w < 4) return;

        var thickness = TrackThickness;
        var pad = Padding;
        var left = pad;
        var trackWidth = Math.Max(1, w - pad * 2);
        var top = (h - thickness) / 2;

        var accent = TryFindResource("Accent") as Brush ?? Brushes.Orange;
        var track = WithAlpha(TryFindResource("TextSoft") as Brush, 0x30, Colors.White);

        dc.DrawRoundedRectangle(track, null, new Rect(left, top, trackWidth, thickness), thickness / 2, thickness / 2);

        var fillWidth = trackWidth * _progress;
        if (fillWidth > 0.5)
        {
            dc.DrawRoundedRectangle(accent, null,
                new Rect(left, top, Math.Max(fillWidth, thickness), thickness), thickness / 2, thickness / 2);
        }

        if (IsInteractive && (_hover || _dragging))
        {
            var thumb = new Point(left + fillWidth, h / 2);
            dc.DrawEllipse(Brushes.White, new Pen(accent, 2), thumb, _dragging ? 7 : 6, _dragging ? 7 : 6);
        }
    }
}
