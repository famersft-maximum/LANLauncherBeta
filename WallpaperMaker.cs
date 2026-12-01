using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace LANLauncher;

/// <summary>
/// Зимние обои LANLauncher: небольшой логотип и название по центру, мягкий свет цвета выбранной схемы,
/// падающий снег, сугробы, еловые ветки по углам и гирлянда сверху. Рисуются под нужное разрешение (Full HD, 2K, 4K).
/// </summary>
public static class WallpaperMaker
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, string value, uint winIni);

    private static readonly Color[] BulbColors =
    {
        Color.FromRgb(0x7F, 0xD4, 0xFF), Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0x5C, 0x9D, 0xFF),
        Color.FromRgb(0xFF, 0xE9, 0xA8), Color.FromRgb(0xB7, 0xA4, 0xFF), Color.FromRgb(0x8F, 0xF0, 0xD8)
    };

    public static string Folder => Path.Combine(LauncherSettings.DataDir, "Wallpapers");

    public static string Create(int width, int height)
    {
        var accent = Application.Current.Resources["Accent"] is SolidColorBrush brush ? brush.Color : Color.FromRgb(0x5C, 0xC8, 0xFF);
        var random = new Random(2026);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var full = new Rect(0, 0, width, height);
            var cx = width / 2.0;
            var cy = height / 2.0;

            // Фон окрашен в цвет схемы (у «Зимы» это глубокий синий)
            var top = Mix(Colors.Black, accent, 0.08);
            var bottom = Mix(Colors.Black, accent, 0.035);
            dc.DrawRectangle(new LinearGradientBrush(top, bottom, 90), null, full);

            // Мягкий свет от логотипа: заметно слабее прежнего
            dc.DrawRectangle(Glow(cx, cy, height * 0.95, height * 0.70, accent, 0x46), null, full);
            dc.DrawRectangle(Glow(cx, cy, height * 0.36, height * 0.26, Lighten(accent), 0x44), null, full);

            DrawSnowdrifts(dc, width, height, accent);
            DrawBranch(dc, new Point(-width * 0.02, -height * 0.03), 34, height * 0.50, height * 0.0135, random, 1);
            DrawBranch(dc, new Point(width * 1.02, -height * 0.03), 146, height * 0.50, height * 0.0135, random, -1);
            DrawBranch(dc, new Point(-width * 0.02, height * 1.02), -32, height * 0.34, height * 0.0110, random, -1);
            DrawBranch(dc, new Point(width * 1.02, height * 1.02), -148, height * 0.34, height * 0.0110, random, 1);
            DrawGarland(dc, width, height, random);
            DrawSnow(dc, width, height, random);

            // Логотип (меньше прежнего)
            var logoSize = height * 0.14;
            var logoRect = new Rect(cx - logoSize / 2, cy - logoSize * 0.85, logoSize, logoSize);
            try
            {
                var logo = new BitmapImage(new Uri("pack://application:,,,/Assets/logo.png", UriKind.Absolute));
                dc.DrawImage(logo, logoRect);
            }
            catch (Exception ex)
            {
                Log.Error("Wallpaper.Logo", ex);
            }

            // Название: меньше и темнее
            var font = Application.Current.Resources["AppFont"] as FontFamily ?? new FontFamily("Segoe UI");
            var titleColor = Dim(Mix(Colors.White, accent, 0.18), 0.78);
            var text = new FormattedText("LANLauncher", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), height * 0.046,
                new SolidColorBrush(titleColor), 1.0);
            dc.DrawText(text, new Point(cx - text.Width / 2, logoRect.Bottom + height * 0.02));
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, $"LANLauncher_{width}x{height}.png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(path)) encoder.Save(stream);
        return path;
    }

    /// <summary>Ставит картинку на рабочий стол (по размеру экрана, без полос).</summary>
    public static bool SetAsDesktop(string path)
    {
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", writable: true))
            {
                key?.SetValue("WallpaperStyle", "10"); // «Заполнить»
                key?.SetValue("TileWallpaper", "0");
            }
            return SystemParametersInfo(0x0014, 0, path, 0x01 | 0x02);
        }
        catch (Exception ex)
        {
            Log.Error("Wallpaper.Set", ex);
            return false;
        }
    }

    // ---------- Украшения ----------

    private static void DrawSnowdrifts(DrawingContext dc, int w, int h, Color accent)
    {
        var far = Mix(Colors.White, accent, 0.22);
        var near = Mix(Colors.White, accent, 0.10);

        void Hill(double baseY, double amplitude, double phase, Color color, byte alphaTop)
        {
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(new Point(0, h), true, true);
                context.LineTo(new Point(0, baseY), true, false);
                const int steps = 48;
                var points = new List<Point>();
                for (var i = 0; i <= steps; i++)
                {
                    double x = (double)w * i / steps;
                    var y = baseY + amplitude * Math.Sin(x / w * Math.PI * 2 + phase) + amplitude * 0.45 * Math.Sin(x / w * Math.PI * 5 + phase * 2);
                    points.Add(new Point(x, y));
                }
                context.PolyLineTo(points, true, true);
                context.LineTo(new Point(w, h), true, false);
            }
            geometry.Freeze();

            var fill = new LinearGradientBrush(Color.FromArgb(alphaTop, color.R, color.G, color.B), Color.FromArgb(0x08, color.R, color.G, color.B), 90);
            dc.DrawGeometry(fill, null, geometry);
        }

        Hill(h * 0.90, h * 0.018, 0.6, far, 0x70);
        Hill(h * 0.95, h * 0.016, 2.4, near, 0xA0);
    }

    private static void DrawBranch(DrawingContext dc, Point origin, double angleDeg, double length, double unit, Random random, int side)
    {
        var angle = angleDeg * Math.PI / 180;
        var direction = new Vector(Math.Cos(angle), Math.Sin(angle));
        var normal = new Vector(-direction.Y, direction.X);

        var greens = new[]
        {
            Color.FromRgb(0x12, 0x3A, 0x34), Color.FromRgb(0x18, 0x4A, 0x40), Color.FromRgb(0x20, 0x5A, 0x4A)
        };
        var pens = greens.Select(c => new Pen(new SolidColorBrush(c), unit * 0.42) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }).ToArray();
        var snow = new SolidColorBrush(Color.FromArgb(0xE6, 0xF4, 0xFA, 0xFF));
        var stemPen = new Pen(new SolidColorBrush(Color.FromRgb(0x2A, 0x20, 0x1C)), unit * 0.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

        var nodes = (int)(length / (unit * 0.85));
        Point Stem(double t) => origin + direction * (length * t) + normal * (Math.Sin(t * 3.1) * length * 0.04 * side);

        // Ствол ветки
        for (var i = 0; i < nodes; i++)
            dc.DrawLine(stemPen, Stem((double)i / nodes), Stem((double)(i + 1) / nodes));

        // Хвоя: пучки по обе стороны, к концу ветки короче
        for (var i = 1; i <= nodes; i++)
        {
            var t = (double)i / nodes;
            var point = Stem(t);
            var needle = unit * (7.5 - 4.5 * t);

            for (var s = -1; s <= 1; s += 2)
            {
                for (var k = 0; k < 3; k++)
                {
                    var spread = (48 + k * 11 + random.NextDouble() * 8) * Math.PI / 180;
                    var needleAngle = angle + s * spread;
                    var len = needle * (1 - k * 0.14) * (0.85 + random.NextDouble() * 0.3);
                    var end = point + new Vector(Math.Cos(needleAngle), Math.Sin(needleAngle)) * len;
                    dc.DrawLine(pens[random.Next(pens.Length)], point, end);
                }
            }

            // Снежные шапочки
            if (i % 3 == 0)
            {
                var cap = point + normal * (-unit * 0.8 * side);
                dc.DrawEllipse(snow, null, cap, unit * (1.7 - t * 0.8), unit * (0.8 - t * 0.3));
            }
        }

        // Пара ёлочных шариков на ветке
        for (var b = 0; b < 3; b++)
        {
            var t = 0.28 + b * 0.22;
            var point = Stem(t) + normal * (unit * 3.4 * (b % 2 == 0 ? 1 : -1));
            var color = BulbColors[(b * 2 + (side > 0 ? 0 : 1)) % BulbColors.Length];
            dc.DrawEllipse(Glow(point.X, point.Y, unit * 5, unit * 5, color, 0x60), null, point, unit * 5, unit * 5);
            dc.DrawEllipse(new SolidColorBrush(color), null, point, unit * 1.5, unit * 1.5);
        }
    }

    private static void DrawGarland(DrawingContext dc, int w, int h, Random random)
    {
        var segments = Math.Max(6, (int)Math.Round(w / (h * 0.16)));
        var step = (double)w / segments;
        var sag = h * 0.028;
        var top = h * 0.012;

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(0, top), false, false);
            for (var i = 0; i < segments; i++)
                context.QuadraticBezierTo(new Point(i * step + step / 2, top + sag * 2), new Point((i + 1) * step, top), true, true);
        }
        geometry.Freeze();
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0xD0, 0x10, 0x18, 0x22)), h * 0.0018), geometry);

        var index = 0;
        for (var i = 0; i < segments; i++)
        {
            foreach (var t in new[] { 0.27, 0.73 })
            {
                var x = i * step + step * t;
                var y = top + 4 * sag * t * (1 - t);
                var color = BulbColors[index++ % BulbColors.Length];
                var r = h * 0.0065;

                dc.DrawEllipse(Glow(x, y + r * 3, r * 7, r * 7, color, 0x70), null, new Point(x, y + r * 3), r * 7, r * 7);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x24, 0x30, 0x3E)), null, new Rect(x - r * 0.45, y, r * 0.9, r * 0.9));
                dc.DrawEllipse(new SolidColorBrush(color), null, new Point(x, y + r * 2.4), r * 0.8, r * 1.15);
            }
        }
    }

    private static void DrawSnow(DrawingContext dc, int w, int h, Random random)
    {
        var count = (int)(w * h / 9000.0);
        for (var i = 0; i < count; i++)
        {
            var depth = random.NextDouble();
            var radius = h * (0.0007 + depth * depth * 0.0036);
            var alpha = (byte)(70 + depth * 170);
            var x = random.NextDouble() * w;
            var y = random.NextDouble() * h;
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(alpha, 0xF2, 0xF8, 0xFF)), null, new Point(x, y), radius, radius);
        }
    }

    // ---------- Цвета ----------

    private static Brush Glow(double cx, double cy, double rx, double ry, Color color, byte alpha)
    {
        var brush = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            Center = new Point(cx, cy),
            GradientOrigin = new Point(cx, cy),
            RadiusX = rx,
            RadiusY = ry
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, color.R, color.G, color.B), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(alpha / 3), color.R, color.G, color.B), 0.55));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1));
        return brush;
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static Color Dim(Color c, double factor) => Color.FromRgb((byte)(c.R * factor), (byte)(c.G * factor), (byte)(c.B * factor));

    private static Color Lighten(Color c) => Mix(c, Colors.White, 0.25);
}
