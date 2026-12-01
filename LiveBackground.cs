using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Shapes = System.Windows.Shapes;

namespace LANLauncher;

// Живые обои. Раньше каждый кадр двигал фигуры из кода (≈38 кадров/с и рывки на слабых ПК).
// Теперь всё это обычные WPF-анимации трансформаций: их считает отрисовка, интерфейс не тормозит,
// частота кадров равна частоте монитора, а когда окно скрыто или свёрнуто, обои полностью отключаются.
public partial class MainWindow
{
    private enum WallpaperKind { Off, Aurora, Embers, Waves, Stars, Snow }

    private static readonly IEasingFunction SineInOut = new SineEase { EasingMode = EasingMode.EaseInOut };

    private WallpaperKind _wallpaperKind = WallpaperKind.Aurora;
    private readonly Random _random = new();
    private bool _wallpaperHooked;
    private double _builtWidth;
    private double _builtHeight;
    private DispatcherTimer? _wallpaperResize;

    private static Color AccentColor() =>
        Application.Current.Resources["Accent"] is SolidColorBrush brush ? brush.Color : Colors.Orange;

    private static RadialGradientBrush Glow(Color color, byte centerAlpha)
    {
        var brush = new RadialGradientBrush();
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(centerAlpha, color.R, color.G, color.B), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(centerAlpha / 3), color.R, color.G, color.B), 0.5));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1));
        brush.Freeze();
        return brush;
    }

    private static DoubleAnimation Loop(double from, double to, double seconds, bool reverse, IEasingFunction? ease, double beginSeconds = 0) =>
        new(from, to, TimeSpan.FromSeconds(seconds))
        {
            AutoReverse = reverse,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease,
            BeginTime = TimeSpan.FromSeconds(beginSeconds)
        };

    /// <summary>Выбирает обои по названию из настроек (неизвестные названия считаются Aurora).</summary>
    private void ApplyWallpaper(string name)
    {
        _wallpaperKind = name switch
        {
            "Off" => WallpaperKind.Off,
            "Embers" => WallpaperKind.Embers,
            "Waves" => WallpaperKind.Waves,
            "Stars" => WallpaperKind.Stars,
            "Snow" => WallpaperKind.Snow,
            _ => WallpaperKind.Aurora
        };
        BuildWallpaper();
    }

    private void HookWallpaperEvents()
    {
        if (_wallpaperHooked) return;
        _wallpaperHooked = true;

        LiveBackground.SizeChanged += (_, _) =>
        {
            if (_wallpaperKind == WallpaperKind.Off) return;

            var w = LiveBackground.ActualWidth;
            var h = LiveBackground.ActualHeight;
            if (_builtWidth == 0 && w >= 50 && h >= 50)
            {
                BuildWallpaper();
                return;
            }

            // Пересобираем после того, как окно перестали растягивать
            _wallpaperResize ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            _wallpaperResize.Tick -= OnWallpaperResizeDone;
            _wallpaperResize.Tick += OnWallpaperResizeDone;
            _wallpaperResize.Stop();
            _wallpaperResize.Start();
        };

        IsVisibleChanged += (_, _) => UpdateWallpaperVisibility();
        StateChanged += (_, _) => UpdateWallpaperVisibility();
    }

    private void OnWallpaperResizeDone(object? sender, EventArgs e)
    {
        _wallpaperResize?.Stop();
        if (Math.Abs(LiveBackground.ActualWidth - _builtWidth) > 40 || Math.Abs(LiveBackground.ActualHeight - _builtHeight) > 40)
            BuildWallpaper();
    }

    /// <summary>Свёрнутое или скрытое окно (например, при Big Picture) не тратит ресурсы на обои.</summary>
    private void UpdateWallpaperVisibility() =>
        LiveBackground.Visibility = IsVisible && WindowState != WindowState.Minimized ? Visibility.Visible : Visibility.Collapsed;

    private void BuildWallpaper()
    {
        LiveBackground.Children.Clear();
        _builtWidth = 0;
        _builtHeight = 0;

        if (_wallpaperKind == WallpaperKind.Off) return;
        HookWallpaperEvents();

        double w = LiveBackground.ActualWidth, h = LiveBackground.ActualHeight;
        if (w < 50 || h < 50) return; // построим, когда окно получит размер

        var accent = AccentColor();
        switch (_wallpaperKind)
        {
            case WallpaperKind.Aurora: BuildAurora(accent, w, h); break;
            case WallpaperKind.Embers: BuildEmbers(accent, w, h); break;
            case WallpaperKind.Waves: BuildWaves(accent, w, h); break;
            case WallpaperKind.Stars: BuildStars(accent, w, h); break;
            case WallpaperKind.Snow: BuildSnow(accent, w, h); break;
        }
        _builtWidth = w;
        _builtHeight = h;
    }

    private void DetachWallpaperLoop()
    {
        _wallpaperResize?.Stop();
        LiveBackground.Children.Clear();
    }

    // ---------- Aurora: большие мягкие световые пятна ----------

    private void BuildAurora(Color accent, double w, double h)
    {
        var colors = new[] { accent, ColorMath.ShiftHue(accent, -16), ColorMath.ShiftHue(accent, 20) };
        var size = Math.Max(w, h) * 0.85;

        for (var i = 0; i < colors.Length; i++)
        {
            var move = new TranslateTransform();
            var blob = new Shapes.Ellipse
            {
                Width = size,
                Height = size,
                IsHitTestVisible = false,
                Fill = Glow(colors[i], 0x96),
                RenderTransform = move
            };
            Canvas.SetLeft(blob, w * 0.5 - size / 2);
            Canvas.SetTop(blob, h * 0.5 - size / 2);
            LiveBackground.Children.Add(blob);

            var ax = w * 0.42;
            var ay = h * 0.38;
            var phase = i / 3.0;
            move.BeginAnimation(TranslateTransform.XProperty, Loop(-ax, ax, 30 + i * 4, true, SineInOut, -phase * 30));
            move.BeginAnimation(TranslateTransform.YProperty, Loop(-ay, ay, 36 + i * 5, true, SineInOut, -phase * 36));
            blob.BeginAnimation(OpacityProperty, Loop(0.72, 1.0, 8 + i * 2, true, SineInOut, -i * 2.0));
        }
    }

    // ---------- Embers: искры поднимаются вверх ----------

    private void BuildEmbers(Color accent, double w, double h)
    {
        var hot = ColorMath.ShiftHue(accent, 9);
        var glowA = Glow(accent, 0xF5);
        var glowB = Glow(hot, 0xF5);

        for (var i = 0; i < 40; i++)
        {
            var size = 6 + _random.NextDouble() * 18;
            var speed = 16 + _random.NextDouble() * 38;
            var amp = 12 + _random.NextDouble() * 42;
            var sway = 0.4 + _random.NextDouble() * 0.9;
            var alpha = 0.55 + _random.NextDouble() * 0.45;

            var swayMove = new TranslateTransform();
            var rise = new TranslateTransform();
            var spark = new Shapes.Ellipse
            {
                Width = size,
                Height = size,
                IsHitTestVisible = false,
                Fill = i % 3 == 0 ? glowB : glowA,
                Opacity = 0,
                RenderTransform = new TransformGroup { Children = { swayMove, rise } }
            };
            Canvas.SetLeft(spark, _random.NextDouble() * w - size / 2);
            Canvas.SetTop(spark, 0);
            LiveBackground.Children.Add(spark);

            var travel = h * 1.12;
            var seconds = travel / speed;
            var offset = -_random.NextDouble() * seconds; // искры сразу разбросаны по экрану

            rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(h * 1.06, -h * 0.06, TimeSpan.FromSeconds(seconds))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromSeconds(offset)
            });
            swayMove.BeginAnimation(TranslateTransform.XProperty, Loop(-amp, amp, Math.PI / sway, true, SineInOut, offset));

            var fade = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromSeconds(seconds),
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromSeconds(offset)
            };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(alpha, KeyTime.FromPercent(0.1)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(alpha * 0.8, KeyTime.FromPercent(0.7)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
            spark.BeginAnimation(OpacityProperty, fade);
        }
    }

    // ---------- Waves: слои медленных волн снизу ----------

    private void BuildWaves(Color accent, double w, double h)
    {
        for (var i = 0; i < 3; i++)
        {
            var tint = ColorMath.ShiftHue(accent, (i - 1) * 10);
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(0x70 - i * 0x1C), tint.R, tint.G, tint.B), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x08, tint.R, tint.G, tint.B), 1));
            brush.Freeze();

            var length = w * (0.55 + i * 0.20);       // длина одной волны
            var baseY = h * (0.60 + i * 0.12);
            var amplitude = h * (0.055 - i * 0.009);
            var k = 2 * Math.PI / length;
            var total = w + length * 2;
            const int steps = 64;

            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(new Point(0, h), true, true);
                var points = new List<Point>(steps + 1);
                for (var s = 0; s <= steps; s++)
                {
                    var x = total * s / steps;
                    var y = baseY + amplitude * Math.Sin(k * x + i * 1.7) + amplitude * 0.4 * Math.Sin(2 * k * x);
                    points.Add(new Point(x, y));
                }
                context.PolyLineTo(points, true, true);
                context.LineTo(new Point(total, h), true, true);
            }
            geometry.Freeze();

            var shift = new TranslateTransform();
            var wave = new Shapes.Path { Data = geometry, Fill = brush, IsHitTestVisible = false, RenderTransform = shift };
            Canvas.SetLeft(wave, -length);
            Canvas.SetTop(wave, 0);
            LiveBackground.Children.Add(wave);

            // Сдвиг ровно на одну длину волны выглядит как бесконечное движение
            var seconds = 2 * Math.PI / (0.32 + i * 0.16);
            var forward = i % 2 == 0;
            shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(forward ? 0 : length, forward ? length : 0, TimeSpan.FromSeconds(seconds))
            {
                RepeatBehavior = RepeatBehavior.Forever
            });
        }
    }

    // ---------- Stars: мерцающие звёзды и редкие падающие ----------

    private void BuildStars(Color accent, double w, double h)
    {
        var white = new SolidColorBrush(Color.FromArgb(0xF0, 0xFF, 0xF4, 0xE8));
        white.Freeze();
        var warm = new SolidColorBrush(Color.FromArgb(0xF0, accent.R, accent.G, accent.B));
        warm.Freeze();

        for (var i = 0; i < 80; i++)
        {
            var size = 1.2 + _random.NextDouble() * (i % 9 == 0 ? 3.4 : 1.8);
            var alpha = 0.45 + _random.NextDouble() * 0.55;
            var star = new Shapes.Ellipse
            {
                Width = size,
                Height = size,
                IsHitTestVisible = false,
                Fill = i % 5 == 0 ? warm : white,
                Opacity = alpha
            };
            Canvas.SetLeft(star, _random.NextDouble() * w);
            Canvas.SetTop(star, _random.NextDouble() * h);
            LiveBackground.Children.Add(star);

            var half = 0.8 + _random.NextDouble() * 2.6;
            star.BeginAnimation(OpacityProperty, Loop(alpha * 0.12, alpha, half, true, SineInOut, -_random.NextDouble() * half * 2));
        }

        var trail = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        trail.GradientStops.Add(new GradientStop(Color.FromArgb(0, accent.R, accent.G, accent.B), 0));
        trail.GradientStops.Add(new GradientStop(Color.FromArgb(0xE6, 0xFF, 0xEE, 0xD8), 1));
        trail.Freeze();

        var move = new TranslateTransform();
        var shooting = new Shapes.Rectangle
        {
            Width = 170,
            Height = 2,
            Fill = trail,
            Opacity = 0,
            IsHitTestVisible = false,
            RenderTransform = new TransformGroup { Children = { new RotateTransform(28), move } }
        };
        Canvas.SetLeft(shooting, w * (0.05 + _random.NextDouble() * 0.5));
        Canvas.SetTop(shooting, h * (0.03 + _random.NextDouble() * 0.30));
        LiveBackground.Children.Add(shooting);

        const double cycle = 11;
        var travel = w * 0.42;
        var slope = Math.Tan(28 * Math.PI / 180);

        DoubleAnimationUsingKeyFrames Track(double end)
        {
            var track = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromSeconds(cycle),
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromSeconds(3)
            };
            track.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            track.KeyFrames.Add(new LinearDoubleKeyFrame(end, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.1))));
            track.KeyFrames.Add(new LinearDoubleKeyFrame(end, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(cycle))));
            return track;
        }

        move.BeginAnimation(TranslateTransform.XProperty, Track(travel));
        move.BeginAnimation(TranslateTransform.YProperty, Track(travel * slope));

        var glow = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromSeconds(cycle),
            RepeatBehavior = RepeatBehavior.Forever,
            BeginTime = TimeSpan.FromSeconds(3)
        };
        glow.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        glow.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.5))));
        glow.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.1))));
        glow.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(cycle))));
        shooting.BeginAnimation(OpacityProperty, glow);
    }

    // ---------- Snow: падающий снег ----------

    private void BuildSnow(Color accent, double w, double h)
    {
        var tint = ColorMath.ShiftHue(accent, 0);
        var soft = new RadialGradientBrush();
        soft.GradientStops.Add(new GradientStop(Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF), 0));
        soft.GradientStops.Add(new GradientStop(Color.FromArgb(0x70, 0xE6, 0xF4, 0xFF), 0.45));
        soft.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, tint.R, tint.G, tint.B), 1));
        soft.Freeze();

        var count = (int)Math.Clamp(w * h / 14000, 50, 130);
        for (var i = 0; i < count; i++)
        {
            var depth = _random.NextDouble();                 // 0 — далеко (мелкий и медленный), 1 — близко
            var size = 2.5 + depth * depth * 9;
            var speed = 22 + depth * 62;
            var sway = 8 + _random.NextDouble() * 34;
            var alpha = 0.35 + depth * 0.6;

            var swayMove = new TranslateTransform();
            var fall = new TranslateTransform();
            var flake = new Shapes.Ellipse
            {
                Width = size,
                Height = size,
                IsHitTestVisible = false,
                Fill = soft,
                Opacity = alpha,
                RenderTransform = new TransformGroup { Children = { swayMove, fall } }
            };
            Canvas.SetLeft(flake, _random.NextDouble() * w);
            Canvas.SetTop(flake, 0);
            LiveBackground.Children.Add(flake);

            var travel = h + 40;
            var seconds = travel / speed;
            var offset = -_random.NextDouble() * seconds;

            fall.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-20, h + 20, TimeSpan.FromSeconds(seconds))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromSeconds(offset)
            });
            swayMove.BeginAnimation(TranslateTransform.XProperty, Loop(-sway, sway, 2.5 + _random.NextDouble() * 3.5, true, SineInOut, offset));
        }
    }
}
