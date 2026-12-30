using System.Runtime.InteropServices;

namespace licinm.Services;

/// <summary>
/// 为无边框主窗设置圆角。Windows 11 交给 DWM 做抗锯齿圆角和透明外角；
/// 旧系统不支持该属性时，退回到窗口区域裁圆，不影响内部控件或拖动。
/// </summary>
internal static class WindowCorners
{
    private const int DwmWindowCornerPreference = 33;
    private const int DwmWindowCornerRound = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int widthDiameter, int heightDiameter);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr graphicsObject);

    public static void Apply(IntPtr hwnd, int width, int height, int fallbackRadius)
    {
        if (hwnd == IntPtr.Zero) return;
        int preference = fallbackRadius <= 0 ? 1 : DwmWindowCornerRound;
        try
        {
            if (DwmSetWindowAttribute(hwnd, DwmWindowCornerPreference, ref preference, sizeof(int)) == 0) return;
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }

        if (fallbackRadius <= 0)
        {
            SetWindowRgn(hwnd, IntPtr.Zero, true);
            return;
        }
        if (width <= 0 || height <= 0) return;
        int diameter = fallbackRadius * 2;
        IntPtr region = CreateRoundRectRgn(0, 0, width + 1, height + 1, diameter, diameter);
        if (region == IntPtr.Zero) return;
        if (SetWindowRgn(hwnd, region, true) == 0) DeleteObject(region);
    }
}
