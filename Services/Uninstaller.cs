using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Win32;

namespace licinm.Services;

/// <summary>
/// 软件内卸载：程序先从临时的已校验副本启动一个很小的命令行助手，父进程正常交还音频并退出，
/// 助手再删除原 EXE、旁边由本软件生成的校验/更新残留、自己的开机启动项和本机数据。
/// 删除不可恢复，所以 TryLaunch 只会在用户明确确认后调用；助手路径必须位于临时目录且不是用户文件。
/// </summary>
internal static class Uninstaller
{
    private const string HelperSwitch = "--apply-uninstall";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "licinm";
    private const string ExecutableName = "Lisrain.exe";
    private const string HelperFolderPrefix = "lisrain-uninstall-";

    /// <summary>父进程退出前调用。复制并校验助手成功后返回 true；此后应立刻执行正常的退出流程。</summary>
    public static bool TryLaunch(out string error)
    {
        error = string.Empty;
        string? helperFolder = null;
        try
        {
            if (RuntimePermissions.IsLowIntegrity)
            {
                error = "Lisrain 正在受限权限下运行，无法清理开机启动项。请退出后以普通权限运行 Lisrain.exe 再卸载，或按 README 的卸载步骤手动删除。";
                return false;
            }
            string? raw = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(raw) || !string.IsNullOrEmpty(typeof(Uninstaller).Assembly.Location))
            {
                error = "当前不是以单文件 Lisrain.exe 运行，无法使用自动卸载。";
                return false;
            }
            string target = Path.GetFullPath(raw);
            if (!Path.GetFileName(target).Equals(ExecutableName, StringComparison.OrdinalIgnoreCase) || !File.Exists(target))
            {
                error = "只支持卸载单独运行的 Lisrain.exe，当前可执行文件路径不受支持：" + target;
                return false;
            }

            helperFolder = Path.Combine(Path.GetTempPath(), HelperFolderPrefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(helperFolder);
            string helper = Path.Combine(helperFolder, ExecutableName);
            File.Copy(target, helper, false);
            string sourceHash = HashFile(target), helperHash = HashFile(helper);
            if (!string.Equals(sourceHash, helperHash, StringComparison.Ordinal))
                throw new IOException("卸载助手的副本与当前程序不一致。");

            var start = new ProcessStartInfo(helper)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = helperFolder
            };
            start.ArgumentList.Add(HelperSwitch);
            start.ArgumentList.Add(target);
            start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            using var child = Process.Start(start);
            if (child == null) throw new IOException("Windows 没有启动卸载助手。");
            helperFolder = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (helperFolder != null)
            {
                try { Directory.Delete(helperFolder, true); } catch { }
            }
        }
    }

    /// <summary>普通启动返回 null；只有带有完整助手参数的副本才运行卸载并返回退出码，不会创建窗口或托盘。</summary>
    public static int? RunIfRequested(string[] args)
    {
        if (args.Length == 0 || !string.Equals(args[0], HelperSwitch, StringComparison.Ordinal)) return null;
        string? safeHelperFolder = null;
        try
        {
            if (args.Length != 3 || !int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out int oldPid) || oldPid <= 0 || oldPid == Environment.ProcessId)
                throw new ArgumentException("卸载助手收到的参数不完整。");
            string? helper = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(helper)) throw new InvalidOperationException("找不到卸载助手的路径。");
            string helperPath = Path.GetFullPath(helper);
            string? helperFolder = Path.GetDirectoryName(helperPath);
            string tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (string.IsNullOrWhiteSpace(helperFolder) || !helperFolder.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(helperFolder).StartsWith(HelperFolderPrefix, StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(helperPath).Equals(ExecutableName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("卸载助手不在允许的临时位置，已中止。");

            string target = Path.GetFullPath(args[1]);
            if (!Path.GetFileName(target).Equals(ExecutableName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(target, helperPath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("卸载目标不是可移除的 Lisrain.exe，已中止。");
            safeHelperFolder = helperFolder;
            var errors = Uninstall(target, oldPid);
            if (errors.Count > 0)
            {
                ShowReport("Lisrain 没有全部卸载干净：\n\n" + string.Join("\n", errors));
                return 3;
            }
            return 0;
        }
        catch (Exception ex)
        {
            ShowReport("无法执行自动卸载：\n\n" + ex.Message);
            return 3;
        }
        finally
        {
            if (safeHelperFolder != null) TryScheduleCleanup(safeHelperFolder);
        }
    }

    private static List<string> Uninstall(string target, int oldPid)
    {
        var errors = new List<string>();
        if (!WaitForExit(oldPid, TimeSpan.FromSeconds(45)))
        {
            errors.Add("原程序没有在 45 秒内退出，没有删除任何文件。");
            return errors;
        }
        // 等待日志与单文件句柄随进程彻底释放；随后才允许删除。
        Thread.Sleep(250);

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (key?.GetValue(RunValue) is string command && command.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0)
                key.DeleteValue(RunValue, false);
        }
        catch (Exception ex)
        {
            errors.Add("移除「随电脑启动」项失败：" + ex.Message);
        }

        foreach (string file in new[] { target + ".sha256", target + ".previous", target + ".update-new", target })
        {
            string? failure = DeleteFileWithRetry(file);
            if (failure != null) errors.Add("删除 " + file + " 失败：" + failure);
        }

        foreach (string folder in DataFolders())
        {
            string? failure = DeleteFolderWithRetry(folder);
            if (failure != null) errors.Add("删除 " + folder + " 失败：" + failure);
        }
        return errors;
    }

    private static IEnumerable<string> DataFolders()
    {
#if LICINM_TESTING
        string? testRoot = Environment.GetEnvironmentVariable("LICINM_TEST_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(testRoot) && Path.IsPathFullyQualified(testRoot))
            yield return Path.GetFullPath(Path.Combine(testRoot, "licinm"));
#else
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(profile)) yield return Path.Combine(profile, "licinm");
        string temp = Path.GetTempPath();
        string fallback = Path.Combine(temp, "licinm");
        if (!string.Equals(fallback, Path.Combine(profile, "licinm"), StringComparison.OrdinalIgnoreCase)) yield return fallback;
#endif
    }

    private static bool WaitForExit(int pid, TimeSpan timeout)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.WaitForExit((int)timeout.TotalMilliseconds);
        }
        catch (ArgumentException) { return true; }
        catch { return false; }
    }

    private static string? DeleteFileWithRetry(string path)
    {
        string? last = null;
        for (int attempt = 0; attempt < 12; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return null;
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
                if (!File.Exists(path)) return null;
            }
            catch (Exception ex) { last = ex.Message; }
            Thread.Sleep(200);
        }
        return last ?? "文件仍然存在。";
    }

    private static string? DeleteFolderWithRetry(string path)
    {
        string? last = null;
        for (int attempt = 0; attempt < 16; attempt++)
        {
            try
            {
                if (!Directory.Exists(path)) return null;
                Directory.Delete(path, true);
                if (!Directory.Exists(path)) return null;
            }
            catch (Exception ex) { last = ex.Message; }
            Thread.Sleep(250);
        }
        return last ?? "目录仍然存在。";
    }

    private static string HashFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>助手仍占用自己的临时副本和执行中的解包文件，退出后再由无窗口 cmd 回收这两处缓存。</summary>
    private static void TryScheduleCleanup(string helperFolder)
    {
        try
        {
            string extractFolder = Path.Combine(Path.GetTempPath(), ".net", "Lisrain");
            string command = $"ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"{helperFolder}\" & rmdir /s /q \"{extractFolder}\"";
            var start = new ProcessStartInfo("cmd.exe")
            {
                Arguments = "/d /s /c \"" + command + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.GetTempPath()
            };
            Process.Start(start)?.Dispose();
        }
        catch { }
    }

    private static void ShowReport(string message)
    {
        try { MessageBox.Show(message, "Lisrain 卸载", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        catch { }
    }
}
