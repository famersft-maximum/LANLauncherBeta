using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace LANLauncher;

/// <summary>Системные настройки окон-оверлеев: не забирать фокус у игры, поверх всех окон, сквозные клики.</summary>
internal static class OverlayNative
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private static readonly IntPtr HwndTopmost = new(-1);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    /// <summary>Окно не получает фокус и не появляется в Alt+Tab.</summary>
    public static void Prepare(Window window, bool clickThrough)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        var style = GetWindowLong(hwnd, GwlExStyle) | WsExToolWindow | WsExNoActivate;
        if (clickThrough) style |= WsExTransparent;
        SetWindowLong(hwnd, GwlExStyle, style);
    }

    /// <summary>Клики «проваливаются» сквозь окно — оверлей не мешает играть.</summary>
    public static void SetClickThrough(Window window, bool enabled)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        var style = GetWindowLong(hwnd, GwlExStyle);
        style = enabled ? style | WsExTransparent : style & ~WsExTransparent;
        SetWindowLong(hwnd, GwlExStyle, style);
    }

    /// <summary>Игры и другие окна «поверх всех» могут перекрыть оверлей — возвращаем его наверх.</summary>
    public static void KeepOnTop(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
    }
}

/// <summary>Общее поведение окон-оверлеев: внешний вид из настроек, перетаскивание, пересчёт позиции у угла.</summary>
internal interface IOverlay
{
    void ApplyAppearance(LauncherSettings settings);
    event Action? Moved;
    event Action? LayoutChanged;
}
