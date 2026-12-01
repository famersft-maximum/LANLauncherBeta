using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace LANLauncher;

/// <summary>Размытие фона окна (blur-behind), скруглённая область и границы развёрнутого окна.</summary>
internal static class WindowEffects
{
    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x; public int y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int left; public int top; public int right; public int bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int ellipseWidth, int ellipseHeight);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwcpDoNotRound = 1;
    private const int DwmColorNone = unchecked((int)0xFFFFFFFE);

    private const int WcaAccentPolicy = 19;
    private const int AccentDisabled = 0;
    private const int AccentEnableBlurBehind = 3;
    private const int WmGetMinMaxInfo = 0x0024;
    private const uint MonitorDefaultToNearest = 2;

    /// <summary>
    /// Включает или выключает размытие. При включении окно обрезается по скруглённому прямоугольнику,
    /// чтобы размытый фон не выглядывал за скруглёнными углами. В развёрнутом виде углы не скругляются.
    /// </summary>
    public static void Apply(Window window, bool blur, double cornerRadiusDip)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            DisableSystemFrame(hwnd);
            SetAccent(hwnd, blur ? AccentEnableBlurBehind : AccentDisabled);

            bool rounded = blur && cornerRadiusDip > 0 && window.WindowState != WindowState.Maximized && window.ActualWidth > 0;
            if (rounded)
            {
                double scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
                int w = (int)Math.Round(window.ActualWidth * scale);
                int h = (int)Math.Round(window.ActualHeight * scale);
                // Диаметр чуть меньше: кромка со сглаживанием (полупрозрачная) обрезается и не светится размытием
                int d = Math.Max(2, (int)Math.Round(cornerRadiusDip * 2 * scale) - 2);
                SetWindowRgn(hwnd, CreateRoundRectRgn(0, 0, w + 1, h + 1, d, d), true);
            }
            else
            {
                SetWindowRgn(hwnd, IntPtr.Zero, true);
            }
        }
        catch
        {
            // Размытие не поддерживается этой версией Windows — окно просто остаётся полупрозрачным.
        }
    }

    /// <summary>
    /// Windows 11 сама скругляет окна и рисует вокруг них светлую рамку и тень. Поверх нашего скругления
    /// это даёт «прозрачный уголок» — отключаем системное скругление и рамку.
    /// </summary>
    private static void DisableSystemFrame(IntPtr hwnd)
    {
        try
        {
            var preference = DwmwcpDoNotRound;
            DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref preference, sizeof(int));
            var color = DwmColorNone;
            DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref color, sizeof(int));
        }
        catch
        {
            // старая версия Windows: этих параметров там нет, и они не нужны
        }
    }

    private static void SetAccent(IntPtr hwnd, int state)
    {
        var accent = new AccentPolicy { AccentState = state };
        int size = Marshal.SizeOf(accent);
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WcaAccentPolicy,
                Data = ptr,
                SizeOfData = size
            };
            SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    /// <summary>Чтобы развёрнутое окно без рамки не закрывало панель задач.</summary>
    public static void InstallMaximizeHook(Window window)
    {
        var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
        source?.AddHook(WndProc);
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmGetMinMaxInfo)
        {
            try
            {
                var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
                if (monitor != IntPtr.Zero)
                {
                    var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                    if (GetMonitorInfo(monitor, ref info))
                    {
                        mmi.ptMaxPosition.x = Math.Abs(info.rcWork.left - info.rcMonitor.left);
                        mmi.ptMaxPosition.y = Math.Abs(info.rcWork.top - info.rcMonitor.top);
                        mmi.ptMaxSize.x = Math.Abs(info.rcWork.right - info.rcWork.left);
                        mmi.ptMaxSize.y = Math.Abs(info.rcWork.bottom - info.rcWork.top);
                    }
                }

                var source = HwndSource.FromHwnd(hwnd);
                if (source?.RootVisual is Window window)
                {
                    double scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
                    mmi.ptMinTrackSize.x = (int)Math.Round(window.MinWidth * scale);
                    mmi.ptMinTrackSize.y = (int)Math.Round(window.MinHeight * scale);
                }

                Marshal.StructureToPtr(mmi, lParam, true);
                handled = true;
            }
            catch
            {
                // оставляем стандартное поведение
            }
        }
        return IntPtr.Zero;
    }

    /// <summary>Границы монитора, на котором находится окно, в единицах WPF (DIP).</summary>
    public static Rect GetMonitorBounds(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
            {
                var dpi = VisualTreeHelper.GetDpi(window);
                return new Rect(
                    info.rcMonitor.left / dpi.DpiScaleX,
                    info.rcMonitor.top / dpi.DpiScaleY,
                    (info.rcMonitor.right - info.rcMonitor.left) / dpi.DpiScaleX,
                    (info.rcMonitor.bottom - info.rcMonitor.top) / dpi.DpiScaleY);
            }
        }
        catch
        {
            // запасной вариант ниже
        }
        return new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
    }
}
