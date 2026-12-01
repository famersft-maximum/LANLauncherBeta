using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Shapes = System.Windows.Shapes;

namespace LANLauncher;

/// <summary>Мерцающая гирлянда вдоль верхнего края окна. Лампочки мерцают анимациями прозрачности, поэтому почти не нагружают процессор.</summary>
public sealed class GarlandControl : UserControl
{
    private static readonly Color[] Palette =
    {
        Color.FromRgb(0x7F, 0xD4, 0xFF), Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0x5C, 0x9D, 0xFF),
        Color.FromRgb(0xFF, 0xE9, 0xA8), Color.FromRgb(0xB7, 0xA4, 0xFF), Color.FromRgb(0x8F, 0xF0, 0xD8)
    };

    private readonly Canvas _canvas = new() { IsHitTestVisible = false };
    private readonly Random _random = new(7);
    private readonly DispatcherTimer _resize = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private double _builtWidth;
    private bool _enabled = true;

    public GarlandControl()
    {
        Content = _canvas;
        Height = 54;
        IsHitTestVisible = false;
        ClipToBounds = true;

        _resize.Tick += (_, _) =>
        {
            _resize.Stop();
            Build();
        };
        SizeChanged += (_, _) =>
        {
            if (_builtWidth == 0) Build();
            else
            {
                _resize.Stop();
                _resize.Start();
            }
        };
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (value) Build();
            else
            {
                _canvas.Children.Clear();
                _builtWidth = 0;
            }
        }
    }

    private void Build()
    {
        _canvas.Children.Clear();
        _builtWidth = 0;
        if (!_enabled) return;

        var width = ActualWidth;
        if (width < 120) return;

        const double top = 1.5;
        const double sag = 15;
        var segments = Math.Max(3, (int)Math.Round(width / 125));
        var step = width / segments;

        // Провод
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(0, top), false, false);
            for (var i = 0; i < segments; i++)
            {
                var x0 = i * step;
                context.QuadraticBezierTo(new Point(x0 + step / 2, top + sag * 2), new Point(x0 + step, top), true, true);
            }
        }
        geometry.Freeze();
        var wire = new Shapes.Path
        {
            Data = geometry,
            Stroke = new SolidColorBrush(Color.FromArgb(0xC0, 0x1E, 0x2A, 0x38)),
            StrokeThickness = 1.7,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false
        };
        _canvas.Children.Add(wire);

        // Лампочки: по две на каждую дугу
        var index = 0;
        for (var i = 0; i < segments; i++)
        {
            foreach (var t in new[] { 0.27, 0.73 })
            {
                var x = i * step + step * t;
                var y = top + 4 * sag * t * (1 - t);
                AddBulb(x, y, Palette[index++ % Palette.Length]);
            }
        }
        _builtWidth = width;
    }

    private void AddBulb(double x, double y, Color color)
    {
        // Мягкое свечение вокруг лампочки
        var glowBrush = new RadialGradientBrush();
        glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xB0, color.R, color.G, color.B), 0));
        glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x30, color.R, color.G, color.B), 0.55));
        glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, color.R, color.G, color.B), 1));
        glowBrush.Freeze();

        var glow = new Shapes.Ellipse { Width = 30, Height = 30, Fill = glowBrush, IsHitTestVisible = false };
        Canvas.SetLeft(glow, x - 15);
        Canvas.SetTop(glow, y + 3);
        _canvas.Children.Add(glow);

        // Цоколь
        var socket = new Shapes.Rectangle { Width = 5, Height = 5, RadiusX = 1, RadiusY = 1, Fill = new SolidColorBrush(Color.FromRgb(0x24, 0x30, 0x3E)), IsHitTestVisible = false };
        Canvas.SetLeft(socket, x - 2.5);
        Canvas.SetTop(socket, y);
        _canvas.Children.Add(socket);

        // Колба
        var bulbBrush = new RadialGradientBrush { GradientOrigin = new Point(0.4, 0.3) };
        bulbBrush.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0xFF, 0xFF), 0));
        bulbBrush.GradientStops.Add(new GradientStop(color, 0.5));
        bulbBrush.GradientStops.Add(new GradientStop(Color.FromRgb((byte)(color.R * 0.6), (byte)(color.G * 0.6), (byte)(color.B * 0.6)), 1));
        bulbBrush.Freeze();

        var bulb = new Shapes.Ellipse { Width = 8, Height = 11, Fill = bulbBrush, IsHitTestVisible = false };
        Canvas.SetLeft(bulb, x - 4);
        Canvas.SetTop(bulb, y + 4);
        _canvas.Children.Add(bulb);

        // Мерцание: у каждой лампочки свой темп и фаза
        var half = 0.7 + _random.NextDouble() * 1.6;
        var begin = -_random.NextDouble() * half * 2;
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        var twinkle = new DoubleAnimation(0.35, 1, TimeSpan.FromSeconds(half))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            BeginTime = TimeSpan.FromSeconds(begin),
            EasingFunction = ease
        };
        glow.BeginAnimation(OpacityProperty, twinkle);
        bulb.BeginAnimation(OpacityProperty, new DoubleAnimation(0.65, 1, TimeSpan.FromSeconds(half))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            BeginTime = TimeSpan.FromSeconds(begin),
            EasingFunction = ease
        });
    }
}
