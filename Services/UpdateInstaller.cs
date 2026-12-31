using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace licinm.Services;

/// <summary>
/// 单文件 EXE 的原地替换助手。新版下载后以 --apply-update 启动同一个文件作为临时助手：
/// 等待旧进程释放文件、把新版复制到目标同目录并再次校验哈希，再用 File.Replace 保留备份后换入。
/// 新进程若没撑过启动检查，就恢复备份并重启旧版；替换过程不写入系统目录，也不需要管理员权限。
/// </summary>
internal static class UpdateInstaller
{
    private const string ApplySwitch = "--apply-update";
    private const string PreviousSuffix = ".previous";
    private const string StagingSuffix = ".update-new";

    /// <summary>在退出当前进程前启动助手；参数用列表传递，避免路径中的空格或引号被命令行重新解释。</summary>
    public static bool TryLaunch(string downloadedExe, bool restartHidden, out string error)
    {
        error = string.Empty;
        try
        {
            string? target = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(target) || !File.Exists(target) || !Path.GetExtension(target).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            {
                error = "当前不是以单文件 Lisrain.exe 运行，无法自动替换。";
                return false;
            }
            if (!File.Exists(downloadedExe)) { error = "下载的更新文件不存在。"; return false; }
            string hash;
            using (var stream = new FileStream(downloadedExe, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, FileOptions.SequentialScan))
                hash = Convert.ToHexString(SHA256.HashData(stream));
            var start = new ProcessStartInfo
            {
                FileName = downloadedExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(downloadedExe) ?? Path.GetTempPath()
            };
            start.ArgumentList.Add(ApplySwitch);
            start.ArgumentList.Add(Path.GetFullPath(target));
            start.ArgumentList.Add(Environment.ProcessId.ToString());
            start.ArgumentList.Add(hash);
            start.ArgumentList.Add(restartHidden ? "hidden" : "visible");
            Process.Start(start)?.Dispose();
            Log.Write("Updater: replacement helper launched; exiting the current process.");
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>普通启动返回 null；只有带完整替换参数的助手调用才返回退出码，不会进入托盘或音频流程。</summary>
    public static int? RunApplyIfRequested(string[] args)
    {
        if (args.Length == 0 || !string.Equals(args[0], ApplySwitch, StringComparison.Ordinal)) return null;
        if (args.Length != 5 || !int.TryParse(args[2], out int oldPid) || oldPid <= 0 || !args[4].Equals("hidden") && !args[4].Equals("visible"))
        {
            Log.Write("Update helper received invalid arguments.");
            return 2;
        }
        string target = args[1];
        string expected = args[3].ToLowerInvariant();
        bool hidden = args[4] == "hidden";
        return Apply(target, oldPid, expected, hidden) ? 0 : 3;
    }

    private static bool Apply(string target, int oldPid, string expectedHash, bool restartHidden)
    {
        string? source = Environment.ProcessPath;
        string? folder = Path.GetDirectoryName(target);
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(folder) || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            Log.Write("Update helper: target executable path is invalid.");
            return false;
        }
        string staging = target + StagingSuffix;
        string backup = target + PreviousSuffix;
        try
        {
            Log.Write($"Update helper started for PID {oldPid}.");
            if (!WaitForExit(oldPid, TimeSpan.FromSeconds(45)))
            {
                Log.Write("Update helper: the old process did not exit within 45 seconds; nothing was replaced.");
                return false;
            }
            // 助手本身来自更新目录；执行前再次核对磁盘字节，防止启动前文件被替换或截断。
            string sourceHash;
            using (var stream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, FileOptions.SequentialScan))
                sourceHash = Convert.ToHexString(SHA256.HashData(stream));
            if (!string.Equals(sourceHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                Log.Write("Update helper: its own SHA-256 does not match the expected update; aborted.");
                return false;
            }
            // 不直接跨目录改名：先把字节复制到目标卷上的 .update-new，确认副本完整后再原子换入。
            TryDelete(staging);
            File.Copy(source, staging, false);
            string stagedHash;
            using (var stream = new FileStream(staging, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, FileOptions.SequentialScan))
                stagedHash = Convert.ToHexString(SHA256.HashData(stream));
            if (!string.Equals(stagedHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(staging);
                Log.Write("Update helper: staged copy failed SHA-256 verification; aborted.");
                return false;
            }
            if (File.Exists(backup)) File.Delete(backup);
            // File.Replace 会把旧版保存成 .previous，失败时不必重新下载即可退回。
            File.Replace(staging, target, backup, true);
            Log.Write("Update helper: executable replaced; starting the new version.");
            try
            {
                var start = new ProcessStartInfo(target)
                {
                    UseShellExecute = false,
                    WorkingDirectory = folder
                };
                // 原本隐藏到托盘就安静重启；用户正在看主窗口时才恢复可见窗口。旧偏好应由新进程自行读取。
                if (restartHidden) start.ArgumentList.Add("--background");
                using var started = Process.Start(start);
                if (started == null) throw new IOException("Windows 没有返回新进程。");
                // 给单文件解包和新窗口初始化留一点时间，尽早发现启动即崩溃的更新包。
                Thread.Sleep(900);
                if (started.HasExited)
                    throw new InvalidOperationException($"新版本启动后很快退出（退出码 {started.ExitCode}）。");
                TryDelete(backup);
                Log.Write("Update helper: new version is running; update complete.");
                return true;
            }
            catch (Exception ex)
            {
                // 新版没通过启动检查就恢复旧版；这里不再递归拉取更新，避免反复重启。
                Log.Write("Update helper: new version could not stay running; restoring the previous executable: " + ex.Message);
                RestoreBackup(target, backup);
                try
                {
                    var restart = new ProcessStartInfo(target) { UseShellExecute = false, WorkingDirectory = folder };
                    if (restartHidden) restart.ArgumentList.Add("--background");
                    Process.Start(restart)?.Dispose();
                }
                catch { }
                return false;
            }
        }
        catch (Exception ex)
        {
            Log.Write("Update helper failed: " + ex);
            TryDelete(staging);
            if (File.Exists(target + PreviousSuffix) && !File.Exists(target)) RestoreBackup(target, backup);
            return false;
        }
        finally
        {
            if (source != null && !string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            {
                if (!TryDelete(source)) ScheduleSelfDelete(source);
            }
        }
    }

    private static bool WaitForExit(int pid, TimeSpan timeout)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.WaitForExit((int)timeout.TotalMilliseconds);
        }
        catch (ArgumentException)
        {
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("Update helper could not wait for the old process: " + ex.Message);
            return false;
        }
    }

    /// <summary>把 .previous 还原成可执行文件。还原本身失败时保留备份文件，等待下次启动或人工处理。</summary>
    private static void RestoreBackup(string target, string backup)
    {
        try
        {
            if (!File.Exists(backup)) return;
            TryDelete(target);
            File.Move(backup, target, true);
            Log.Write("Update helper: previous executable restored.");
        }
        catch (Exception ex)
        {
            Log.Write("Update helper could not restore the backup: " + ex.Message);
        }
    }

    private static bool TryDelete(string path)
    {
        try { if (File.Exists(path)) { File.Delete(path); return true; } return true; }
        catch { return false; }
    }

    private static void ScheduleSelfDelete(string path)
    {
        // 运行中的 EXE 通常不能删自己，也不能用 MoveFileEx 的“重启后删除”标志（它需要管理员权限）。
        // 新进程启动 4 秒后会重试清理更新目录；这里只是额外尝试让系统在重启后删除，失败不算更新失败。
        try { MoveFileEx(path, null, 0x4); }
        catch { }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string existingFileName, string? newFileName, int flags);
}
