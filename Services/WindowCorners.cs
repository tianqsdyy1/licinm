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

    /// <summary>
    /// 给无边框主窗设置外圆角。优先让 Windows 11 的 DWM 按 DWMWA_WINDOW_CORNER_PREFERENCE=33、DWMWCP_ROUND=2
    /// 画原生抗锯齿圆角（保留阴影和透明外角）；返回0代表已交给 DWM，此时不能再自己设置窗口 Region。
    /// 只有 API 不可用或调用失败时才走 GDI 区域回退：按物理宽高+1、圆角直径=2×fallbackRadius 建圆角矩形，
    /// SetWindowRgn 成功后所有权交给系统，不要再 DeleteObject；失败时区域未被接管，必须自行 DeleteObject 防止 GDI 泄漏。
    /// width/height 用物理像素，fallbackRadius 由 MainWindow 按逻辑12px乘DPI后传入。
    /// </summary>
    public static void Apply(IntPtr hwnd, int width, int height, int fallbackRadius)
    {
        if (hwnd == IntPtr.Zero) return;
        int preference = DwmWindowCornerRound;
        try
        {
            if (DwmSetWindowAttribute(hwnd, DwmWindowCornerPreference, ref preference, sizeof(int)) == 0) return;
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }

        if (width <= 0 || height <= 0 || fallbackRadius <= 0) return;
        int diameter = fallbackRadius * 2;
        IntPtr region = CreateRoundRectRgn(0, 0, width + 1, height + 1, diameter, diameter);
        if (region == IntPtr.Zero) return;
        if (SetWindowRgn(hwnd, region, true) == 0) DeleteObject(region);
    }
}
