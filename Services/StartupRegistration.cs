using System.IO;
using Microsoft.Win32;

namespace licinm.Services;

public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "licinm";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex)
        {
            Log.Write("Autostart query failed: " + ex.Message);
            return false;
        }
    }

    public static bool TrySetEnabled(bool enabled, out string error)
    {
        error = string.Empty;
        if (RuntimePermissions.IsLowIntegrity)
        {
            error = "Lisrain 正在受限权限下运行，Windows 不允许它修改开机启动项。\n\n请退出后，把新版发布包完整解压到一个普通文件夹，再运行 Lisrain.exe。";
            Log.Write("Autostart unavailable: process is running at low integrity.");
            return false;
        }
        try
        {
            string? exe = Environment.ProcessPath;
            string host = Path.GetFileName(exe ?? string.Empty);
            if (enabled && (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe) || host.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) || host.Equals("testhost.exe", StringComparison.OrdinalIgnoreCase)))
            {
                error = "没有找到可注册的 Lisrain.exe。请直接运行发布包里的 Lisrain.exe，而不是通过 dotnet 命令启动。";
                Log.Write("Autostart refused: the running host is not the Lisrain executable.");
                return false;
            }
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (enabled)
            {
                key.SetValue(ValueName, $"\"{exe}\" --background", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, false);
            }
            Log.Write($"Autostart {(enabled ? "enabled" : "disabled")}.");
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            error = "Windows 没有授予修改当前用户启动项的权限。请确认安全软件没有拦截，并从完整解压的普通文件夹运行 Lisrain.exe。";
            Log.Write("Autostart update failed: access denied.");
            return false;
        }
        catch (Exception ex)
        {
            error = "写入 Windows 启动项时出错：" + ex.Message;
            Log.Write("Autostart update failed: " + ex);
            return false;
        }
    }
}
