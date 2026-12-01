using System.Runtime.InteropServices;

namespace LANLauncher;

/// <summary>Как картинка не родного формата заполняет экран (работает, если это поддерживает драйвер видеокарты).</summary>
public enum DisplayScaling
{
    Default,
    Stretch,
    Center
}

/// <summary>Один режим экрана: разрешение и частота.</summary>
public readonly record struct DisplayMode(int Width, int Height, int Hz)
{
    public double Aspect => Height == 0 ? 0 : (double)Width / Height;

    public bool Is4x3 => Width * 3 == Height * 4;

    public string AspectText => Width * 3 == Height * 4 ? "4:3"
        : Width * 9 == Height * 16 ? "16:9"
        : Width * 10 == Height * 16 ? "16:10"
        : Width * 4 == Height * 5 ? "5:4"
        : Width * 9 == Height * 21 ? "21:9"
        : Aspect.ToString("0.00");

    public string Resolution => $"{Width}×{Height}";

    public override string ToString() => $"{Width}×{Height} · {Hz} Гц";
}

/// <summary>
/// Смена разрешения и частоты основного монитора через Windows (ChangeDisplaySettingsEx).
/// Изменение «динамическое»: в реестр оно не записывается и после перезагрузки сбрасывается само.
/// </summary>
public static class DisplayManager
{
    private const int EnumCurrentSettings = -1;
    private const uint CdsTest = 0x00000002;
    private const uint DmPelsWidth = 0x00080000;
    private const uint DmPelsHeight = 0x00100000;
    private const uint DmDisplayFrequency = 0x00400000;
    private const uint DmDisplayFixedOutput = 0x20000000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DevMode devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string? deviceName, ref DevMode devMode, IntPtr hwnd, uint flags, IntPtr lParam);

    private static DevMode NewDevMode()
    {
        var mode = new DevMode
        {
            dmDeviceName = new string('\0', 32),
            dmFormName = new string('\0', 32)
        };
        mode.dmSize = (ushort)Marshal.SizeOf<DevMode>();
        return mode;
    }

    /// <summary>Текущий режим основного монитора.</summary>
    public static DisplayMode? GetCurrent()
    {
        try
        {
            var mode = NewDevMode();
            if (!EnumDisplaySettings(null, EnumCurrentSettings, ref mode)) return null;
            return new DisplayMode((int)mode.dmPelsWidth, (int)mode.dmPelsHeight, (int)mode.dmDisplayFrequency);
        }
        catch (Exception ex)
        {
            Log.Error("DisplayManager.GetCurrent", ex);
            return null;
        }
    }

    /// <summary>Частота обновления основного монитора (для плавности анимации интерфейса).</summary>
    public static int CurrentRefreshRate => GetCurrent() is { Hz: > 1 } current ? current.Hz : 60;

    /// <summary>Все режимы, которые поддерживает монитор (без повторов, от большего разрешения к меньшему).</summary>
    public static List<DisplayMode> GetModes()
    {
        var result = new HashSet<DisplayMode>();
        try
        {
            for (var i = 0; i < 4096; i++)
            {
                var mode = NewDevMode();
                if (!EnumDisplaySettings(null, i, ref mode)) break;
                if (mode.dmBitsPerPel < 24 || mode.dmPelsWidth < 640 || mode.dmDisplayFrequency < 30) continue;
                result.Add(new DisplayMode((int)mode.dmPelsWidth, (int)mode.dmPelsHeight, (int)mode.dmDisplayFrequency));
            }
        }
        catch (Exception ex)
        {
            Log.Error("DisplayManager.GetModes", ex);
        }

        return result
            .OrderByDescending(m => m.Width)
            .ThenByDescending(m => m.Height)
            .ThenByDescending(m => m.Hz)
            .ToList();
    }

    /// <summary>Переключает монитор в нужный режим. Возвращает текст ошибки или null, если всё получилось.</summary>
    public static string? Apply(DisplayMode target, DisplayScaling scaling = DisplayScaling.Default)
    {
        try
        {
            var mode = NewDevMode();
            if (!EnumDisplaySettings(null, EnumCurrentSettings, ref mode))
                return "Не удалось прочитать текущий режим экрана.";

            if (mode.dmPelsWidth == target.Width && mode.dmPelsHeight == target.Height &&
                (target.Hz <= 0 || mode.dmDisplayFrequency == target.Hz))
                return null; // уже в нужном режиме

            mode.dmPelsWidth = (uint)target.Width;
            mode.dmPelsHeight = (uint)target.Height;
            mode.dmFields = DmPelsWidth | DmPelsHeight;

            if (target.Hz > 0)
            {
                mode.dmDisplayFrequency = (uint)target.Hz;
                mode.dmFields |= DmDisplayFrequency;
            }

            if (scaling != DisplayScaling.Default)
            {
                mode.dmDisplayFixedOutput = scaling == DisplayScaling.Stretch ? 1u : 2u;
                mode.dmFields |= DmDisplayFixedOutput;
            }

            var test = ChangeDisplaySettingsEx(null, ref mode, IntPtr.Zero, CdsTest, IntPtr.Zero);
            if (test != 0) return Describe(test, target);

            var result = ChangeDisplaySettingsEx(null, ref mode, IntPtr.Zero, 0, IntPtr.Zero);
            return result == 0 ? null : Describe(result, target);
        }
        catch (Exception ex)
        {
            Log.Error("DisplayManager.Apply", ex);
            return ex.Message;
        }
    }

    private static string Describe(int code, DisplayMode target) => code switch
    {
        -2 => $"Монитор не поддерживает режим {target}.",
        -1 => "Windows не смогла сменить режим экрана.",
        -3 => "Не удалось записать режим экрана.",
        -4 => "Неверные параметры режима экрана.",
        -5 => "Неверный набор флагов.",
        -6 => "Нужны права администратора для смены режима.",
        1 => "Для смены режима нужна перезагрузка.",
        _ => $"Не удалось сменить режим экрана (код {code})."
    };
}
