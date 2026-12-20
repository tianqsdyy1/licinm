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
                // Try the next location; a locked-down profile should not silence diagnostics or discard preferences.
            }
        }
        return fallback;
    }
}
