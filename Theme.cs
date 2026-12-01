using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace LANLauncher;

/// <summary>Цветовая схема: акцент, фоны, поверхности и цвета текста.</summary>
public sealed record ColorScheme(
    string Key, string Title,
    Color Accent, Color AccentMuted,
    Color Bg0, Color Bg1,
    Color Surface0, Color Surface1,
    Color Edge, Color EdgeStrong,
    Color TextMuted, Color TextSoft);

public enum Look { Standard, Frosted, Flat, Neon, Aurora }

/// <summary>Вариация лаунчера: форма, размеры, прозрачность и характер поверхностей.</summary>
public sealed record LauncherVariation(
    string Key, string Title, string Description, Look Look,
    double WindowRadius, double PanelRadius, double CardRadius, double BarRadius, double ButtonRadius,
    double CardWidth, double CardHeight, double CoverHeight,
    byte WindowAlpha, byte WindowAlphaNoBlur, byte SurfaceAlpha);

public static class ThemeCatalog
{
    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static readonly IReadOnlyList<ColorScheme> Schemes = new[]
    {
        new ColorScheme("orange", "Оранжевый",
            C("#FF7A18"), C("#B85A12"), C("#0C0805"), C("#110B07"), C("#1E140D"), C("#130C07"),
            C("#2E2016"), C("#4A3220"), C("#B39A85"), C("#E6D2C0")),
        new ColorScheme("amber", "Янтарный",
            C("#FFB020"), C("#B8801A"), C("#0C0A05"), C("#110E07"), C("#1F170C"), C("#140F07"),
            C("#2E2412"), C("#4A3A1D"), C("#B8A27F"), C("#EBDCBC")),
        new ColorScheme("sunset", "Закат",
            C("#FF6A3D"), C("#B84B2A"), C("#0D0706"), C("#130A08"), C("#211210"), C("#140B09"),
            C("#321C17"), C("#51302A"), C("#B8978C"), C("#E8CFC6")),
        new ColorScheme("copper", "Медь",
            C("#E08A4E"), C("#A5612F"), C("#0B0806"), C("#100C09"), C("#1D1510"), C("#120D09"),
            C("#2B2018"), C("#45342A"), C("#AF9A8A"), C("#DDCDBE")),
        new ColorScheme("ember", "Жар",
            C("#F25C1A"), C("#A8410F"), C("#0A0605"), C("#0F0907"), C("#1C100B"), C("#110A07"),
            C("#2C1B13"), C("#472A1D"), C("#B09283"), C("#E3CABC")),
        new ColorScheme("winter", "Зима ❄",
            C("#5CC8FF"), C("#3A8CB8"), C("#060A11"), C("#0A111A"), C("#111C2A"), C("#0B1420"),
            C("#1D3146"), C("#2F5070"), C("#8FA6BA"), C("#D2E4F4")),
        new ColorScheme("honey", "Мёд",
            C("#F5A83A"), C("#B07A22"), C("#0B0905"), C("#110E08"), C("#1C1710"), C("#120F09"),
            C("#2C2515"), C("#463A22"), C("#B2A589"), C("#E4D8BE")),
    };

    public static readonly IReadOnlyList<LauncherVariation> Variations = new[]
    {
        new LauncherVariation("standart", "Вариация Standart", "Основная: тёмное стекло и аккуратные акценты",
            Look.Standard, 20, 18, 18, 9, 13, 220, 300, 210, 0xDC, 0xF2, 0xE0),
        new LauncherVariation("minimal", "Вариация Minimal", "Строгие углы, плоские поверхности",
            Look.Flat, 8, 6, 6, 5, 6, 190, 255, 178, 0xF0, 0xF8, 0xFF),
        new LauncherVariation("neon", "Вариация Neon", "Почти чёрный фон и контурное свечение карточек",
            Look.Neon, 14, 14, 14, 8, 10, 220, 300, 210, 0xEA, 0xF6, 0xF0),
        new LauncherVariation("aurora", "Вариация Aurora", "Мягкое сияние в углу окна",
            Look.Aurora, 26, 24, 24, 12, 16, 240, 330, 240, 0xCC, 0xF2, 0xA8),
        new LauncherVariation("soft", "Вариация Soft", "Максимально скруглённые формы",
            Look.Standard, 30, 28, 32, 16, 20, 220, 300, 210, 0xDC, 0xF2, 0xE0),
    };

    public static ColorScheme FindScheme(string? key) =>
        Schemes.FirstOrDefault(s => s.Key == key) ?? Schemes[0];

    public static LauncherVariation FindVariation(string? key) =>
        Variations.FirstOrDefault(v => v.Key == key) ?? Variations[0];
}

/// <summary>Собирает ресурсы приложения (кисти, радиусы, размеры) из схемы и вариации.</summary>
public static class ThemeBuilder
{
    private static Color A(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    private static SolidColorBrush Solid(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>Кромка жидкого стекла: яркий блик в левом верхнем углу, лёгкий отсвет в правом нижнем.</summary>
    private static LinearGradientBrush EdgeLight(byte top, byte middle, byte bottom)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        b.GradientStops.Add(new GradientStop(Color.FromArgb(top, 255, 255, 255), 0.0));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(middle, 255, 255, 255), 0.5));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(bottom, 255, 255, 255), 1.0));
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush Linear(Point from, Point to, Color c0, Color c1)
    {
        var b = new LinearGradientBrush(c0, c1, 0) { StartPoint = from, EndPoint = to };
        b.Freeze();
        return b;
    }

    public static void Apply(ResourceDictionary res, ColorScheme s, LauncherVariation v, bool blur, bool liveWallpaper = false)
    {
        byte wa = blur ? v.WindowAlpha : v.WindowAlphaNoBlur;
        byte sa = v.SurfaceAlpha;
        // Когда включены живые обои, стекло делаем прозрачнее — иначе анимации под ним не видно
        if (liveWallpaper) sa = (byte)Math.Min(sa, (byte)0xA8);
        var white = Colors.White;
        var black = Colors.Black;

        // Общие цвета
        res["Accent"] = Solid(s.Accent);
        res["AccentMuted"] = Solid(s.AccentMuted);
        res["AccentTint"] = Solid(A(s.Accent, 0x1C));
        res["AccentTintHover"] = Solid(A(s.Accent, 0x30));
        res["AccentGlowColor"] = A(s.Accent, 0x70);
        res["AccentGlowFade"] = A(s.Accent, 0x00);

        // Глубокий фон (подложки Big Picture, заставки, затемнение): берётся из схемы, а не зашит в XAML
        var deep = Mix(s.Bg0, Colors.Black, 0.12);
        foreach (var alpha in new byte[] { 0x00, 0x40, 0x59, 0x8C, 0x9A, 0xB0, 0xC0, 0xE6, 0xEE, 0xF0, 0xFF })
        {
            res["Deep" + alpha.ToString("X2")] = A(deep, alpha);
            res["DeepBrush" + alpha.ToString("X2")] = Solid(A(deep, alpha));
        }
        res["TextMuted"] = Solid(s.TextMuted);
        res["TextSoft"] = Solid(s.TextSoft);
        // Непрозрачный фон выпадающих списков (через полупрозрачный просвечивал текст под ним)
        res["PopupBrush"] = Solid(Mix(s.Bg1, s.Surface0, 0.6));

        switch (v.Look)
        {
            case Look.Frosted:
            {
                // Жидкое стекло: тёмная подложка, на панелях мягкий свет сверху, тонкая светлая кромка по контуру.
                var tint = Mix(Mix(s.Bg0, black, 0.35), s.Accent, 0.10);
                var tintEnd = Mix(Mix(s.Bg1, black, 0.45), s.Accent, 0.04);
                res["WindowBrush"] = Linear(new Point(0, 0), new Point(1, 1), A(tint, wa), A(tintEnd, wa));

                var glass = new LinearGradientBrush { StartPoint = new Point(0.15, 0), EndPoint = new Point(0.85, 1) };
                glass.GradientStops.Add(new GradientStop(A(white, 0x2E), 0.0));
                glass.GradientStops.Add(new GradientStop(A(white, 0x12), 0.28));
                glass.GradientStops.Add(new GradientStop(A(white, 0x0A), 0.72));
                glass.GradientStops.Add(new GradientStop(A(white, 0x16), 1.0));
                glass.Freeze();
                res["GlassBrush"] = glass;

                res["Edge"] = EdgeLight(0x70, 0x14, 0x3A);
                res["EdgeStrong"] = EdgeLight(0xA0, 0x26, 0x60);
                res["PanelBrush"] = Solid(A(Mix(Mix(s.Bg1, black, 0.2), white, 0.07), 0xEE));
                res["SoftPanelBrush"] = Solid(A(white, 0x0E));
                res["ControlBrush"] = Solid(A(white, 0x16));
                res["ControlHoverBrush"] = Solid(A(white, 0x2A));
                res["OverlayBrush"] = Solid(A(Mix(s.Bg0, black, 0.4), 0xE8));
                res["BackdropBrush"] = Solid(A(black, 0xB8));
                break;
            }

            case Look.Flat:
                res["WindowBrush"] = Solid(A(s.Bg0, wa));
                res["GlassBrush"] = Solid(A(s.Surface0, sa));
                res["Edge"] = Solid(s.Edge);
                res["EdgeStrong"] = Solid(s.EdgeStrong);
                res["PanelBrush"] = Solid(A(s.Surface0, 0xFF));
                res["SoftPanelBrush"] = Solid(A(s.Surface1, 0xFF));
                res["ControlBrush"] = Solid(A(s.Surface1, 0xFF));
                res["ControlHoverBrush"] = Solid(A(s.Surface0, 0xFF));
                res["OverlayBrush"] = Solid(A(s.Bg0, 0xFA));
                res["BackdropBrush"] = Solid(A(Mix(s.Bg0, black, 0.5), 0xD8));
                break;

            case Look.Neon:
            {
                var deep0 = Mix(s.Bg0, black, 0.55);
                var deep1 = Mix(s.Bg1, black, 0.40);
                res["WindowBrush"] = Linear(new Point(0, 0), new Point(1, 1), A(deep0, wa), A(deep1, wa));
                res["GlassBrush"] = Solid(A(Mix(s.Surface1, black, 0.35), sa));
                res["Edge"] = Solid(A(s.Accent, 0x5A));
                res["EdgeStrong"] = Solid(A(s.Accent, 0xA0));
                res["PanelBrush"] = Solid(A(Mix(s.Surface1, black, 0.30), 0xF6));
                res["SoftPanelBrush"] = Solid(A(Mix(s.Surface1, black, 0.20), 0xB0));
                res["ControlBrush"] = Solid(A(Mix(s.Surface1, black, 0.20), 0xD0));
                res["ControlHoverBrush"] = Solid(Mix(s.Surface1, s.Accent, 0.18));
                res["OverlayBrush"] = Solid(A(deep0, 0xF6));
                res["BackdropBrush"] = Solid(A(black, 0xCC));
                break;
            }

            case Look.Aurora:
            {
                var glow = new RadialGradientBrush
                {
                    Center = new Point(0.12, 0.0),
                    GradientOrigin = new Point(0.12, 0.0),
                    RadiusX = 1.0,
                    RadiusY = 1.25
                };
                glow.GradientStops.Add(new GradientStop(A(Mix(s.Bg0, s.Accent, 0.24), wa), 0.0));
                glow.GradientStops.Add(new GradientStop(A(s.Bg0, wa), 0.55));
                glow.GradientStops.Add(new GradientStop(A(s.Bg1, wa), 1.0));
                glow.Freeze();
                res["WindowBrush"] = glow;
                res["GlassBrush"] = Linear(new Point(0, 0), new Point(0, 1),
                    A(Mix(s.Surface0, s.Accent, 0.08), sa), A(s.Surface1, sa));
                res["Edge"] = Solid(Mix(s.Edge, s.Accent, 0.22));
                res["EdgeStrong"] = Solid(Mix(s.EdgeStrong, s.Accent, 0.22));
                res["PanelBrush"] = Solid(A(s.Surface1, 0xF2));
                res["SoftPanelBrush"] = Solid(A(s.Surface1, 0x90));
                res["ControlBrush"] = Solid(A(s.Surface1, 0xA8));
                res["ControlHoverBrush"] = Solid(s.Surface0);
                res["OverlayBrush"] = Solid(A(s.Bg0, 0xF2));
                res["BackdropBrush"] = Solid(A(Mix(s.Bg0, black, 0.5), 0xCC));
                break;
            }

            default: // Look.Standard
                res["WindowBrush"] = Linear(new Point(0, 0), new Point(1, 1), A(s.Bg0, wa), A(s.Bg1, wa));
                res["GlassBrush"] = Linear(new Point(0, 0), new Point(0, 1), A(s.Surface0, sa), A(s.Surface1, sa));
                res["Edge"] = Solid(s.Edge);
                res["EdgeStrong"] = Solid(s.EdgeStrong);
                res["PanelBrush"] = Solid(A(s.Surface1, 0xF4));
                res["SoftPanelBrush"] = Solid(A(s.Surface1, 0x90));
                res["ControlBrush"] = Solid(A(s.Surface1, 0xB0));
                res["ControlHoverBrush"] = Solid(s.Surface0);
                res["OverlayBrush"] = Solid(A(s.Bg0, 0xF5));
                res["BackdropBrush"] = Solid(A(Mix(s.Bg0, black, 0.5), 0xCC));
                break;
        }

        // Форма и размеры
        res["WindowRadius"] = new CornerRadius(v.WindowRadius);
        res["WindowInnerRadius"] = new CornerRadius(Math.Max(0, v.WindowRadius - 1));
        res["PanelRadius"] = new CornerRadius(v.PanelRadius);
        res["CardRadius"] = new CornerRadius(v.CardRadius);
        double inner = Math.Max(0, v.CardRadius - 1);
        res["CardCoverRadius"] = new CornerRadius(inner, inner, 0, 0);
        res["BarRadius"] = new CornerRadius(v.BarRadius);
        res["ButtonRadius"] = new CornerRadius(v.ButtonRadius);

        // Свечение карточек — только у Neon
        if (v.Look == Look.Neon)
        {
            var glowEffect = new DropShadowEffect
            {
                Color = s.Accent,
                BlurRadius = 16,
                ShadowDepth = 0,
                Opacity = 0.35
            };
            glowEffect.Freeze();
            res["CardEffect"] = glowEffect;
        }
        else
        {
            res["CardEffect"] = null;
        }
    }
}

/// <summary>Пункт в списках настроек (цвет или вариация).</summary>
public sealed class OptionItem : INotifyPropertyChanged
{
    private bool _isSelected;

    public required string Key { get; init; }
    public required string Title { get; init; }
    public string Subtitle { get; init; } = "";
    public Brush? Swatch { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Сохраняемые настройки лаунчера (%LocalAppData%\LANLauncher\settings.json).</summary>
public sealed class LauncherSettings
{
    public string Scheme { get; set; } = "orange";
    public string Variation { get; set; } = "standart";
    public bool Blur { get; set; } = true;
    public string Wallpaper { get; set; } = "Aurora";

    /// <summary>Гирлянда сверху окна лаунчера.</summary>
    public bool Garland { get; set; } = true;
    public int Scale { get; set; } = 100;
    public bool ShowNowPlaying { get; set; } = true;
    public string Font { get; set; } = "Segoe UI Variable Text";

    // ----- Big Picture -----
    public double BpScale { get; set; } = 1.0;
    public string BpPadLayout { get; set; } = "Xbox";
    public string BpLayout { get; set; } = "Classic";
    public bool BpShowPlayer { get; set; } = true;
    public bool BpShowHints { get; set; } = true;

    // ----- Гейминг -----
    public bool BoostPower { get; set; } = true;
    public bool BoostMemory { get; set; } = true;
    public bool BoostDns { get; set; }
    public bool BoostKillApps { get; set; }
    public string BoostKillList { get; set; } = "chrome,msedge,OneDrive,Teams,Skype";
    public bool BoostAuto { get; set; }

    /// <summary>Версия формата настроек (нужна, чтобы один раз обновить шрифт по умолчанию).</summary>
    public int Version { get; set; }

    // Виджеты поверх экрана: производительность
    public bool PerfEnabled { get; set; }
    public bool PerfShowFps { get; set; } = true;
    public bool PerfShowCpu { get; set; } = true;
    public bool PerfShowGpu { get; set; } = true;
    public bool PerfShowGpuTemp { get; set; } = true;
    public bool PerfShowRam { get; set; } = true;
    public bool PerfShowVram { get; set; }
    public int PerfScale { get; set; } = 100;
    public int PerfRadius { get; set; } = 14;
    public string PerfCorner { get; set; } = "TopRight";
    public double? PerfLeft { get; set; }
    public double? PerfTop { get; set; }

    // Виджеты поверх экрана: сеть (пинг до сервера)
    public bool NetEnabled { get; set; }
    public string NetHost { get; set; } = "1.1.1.1";
    public int NetScale { get; set; } = 100;
    public int NetRadius { get; set; } = 14;
    public string NetCorner { get; set; } = "TopLeft";
    public double? NetLeft { get; set; }
    public double? NetTop { get; set; }

    // Виджеты поверх экрана: игровая сессия и напоминание о перерыве
    public bool SessionEnabled { get; set; }
    public int SessionScale { get; set; } = 100;
    public int SessionRadius { get; set; } = 14;
    public string SessionCorner { get; set; } = "BottomLeft";
    public double? SessionLeft { get; set; }
    public double? SessionTop { get; set; }
    public bool BreakReminder { get; set; } = true;
    public int BreakMinutes { get; set; } = 60;

    // Виджеты поверх экрана: прицел
    public bool CrosshairEnabled { get; set; }
    public string CrosshairStyle { get; set; } = "Cross";
    public int CrosshairSize { get; set; } = 14;
    public int CrosshairThickness { get; set; } = 2;
    public int CrosshairGap { get; set; } = 4;
    public string CrosshairColor { get; set; } = "Accent";
    public int CrosshairOpacity { get; set; } = 90;
    public bool CrosshairOutline { get; set; } = true;

    // Виджеты поверх экрана: плеер
    public bool PlayerWidgetEnabled { get; set; }
    public int PlayerScale { get; set; } = 100;
    public int PlayerRadius { get; set; } = 18;
    public string PlayerCorner { get; set; } = "BottomRight";
    public double? PlayerLeft { get; set; }
    public double? PlayerTop { get; set; }

    public static string DataDir { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LANLauncher");

    private static string FilePath => System.IO.Path.Combine(DataDir, "settings.json");

    public static LauncherSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(FilePath)) ?? new LauncherSettings();
                loaded.Migrate();
                return loaded;
            }
        }
        catch
        {
            // повреждённый файл — начинаем с настроек по умолчанию
        }
        return new LauncherSettings { Version = CurrentVersion };
    }

    private const int CurrentVersion = 2;

    private void Migrate()
    {
        if (Version >= CurrentVersion) return;

        // Версия 2: новый шрифт по умолчанию (Bahnschrift был слишком узким и «техническим»)
        if (string.IsNullOrWhiteSpace(Font) || Font == "Bahnschrift") Font = "Segoe UI Variable Text";
        Version = CurrentVersion;
        Save();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // не критично
        }
    }
}
