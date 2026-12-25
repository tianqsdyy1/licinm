using System.IO;

namespace licinm.Services;

internal static class Storage
{
    public static string Prepare(string leaf)
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(profile))
            candidates.Add(string.IsNullOrEmpty(leaf) ? Path.Combine(profile, "licinm") : Path.Combine(profile, "licinm", leaf));
        string fallback = string.IsNullOrEmpty(leaf) ? Path.Combine(Path.GetTempPath(), "licinm") : Path.Combine(Path.GetTempPath(), "licinm", leaf);
        candidates.Add(fallback);
        foreach (var candidate in candidates)
        {
            try
            {
                Directory.CreateDirectory(candidate);
                string probe = Path.Combine(candidate, ".write-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return candidate;
            }
            catch
            {
                // 继续尝试下一个位置；用户配置文件受限时，不应静默丢失诊断日志或偏好设置。
            }
        }
        return fallback;
    }
}
