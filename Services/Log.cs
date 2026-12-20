using System.IO;
using System.Text;

namespace licinm.Services;

public static class Log
{
    private static readonly object Gate = new();
    public static string DirectoryPath { get; } = Storage.Prepare("Logs");
    public static string FilePath => Path.Combine(DirectoryPath, "licinm.log");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(DirectoryPath);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 1_500_000)
                {
                    var old = FilePath + ".old";
                    File.Delete(old);
                    File.Move(FilePath, old);
                }
                File.AppendAllText(FilePath, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}{Environment.NewLine}", new UTF8Encoding(false));
            }
        }
        catch
        {
            // Diagnostics must never take the audio receiver down.
        }
    }

    public static void OpenFolder()
    {
        System.IO.Directory.CreateDirectory(DirectoryPath);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{DirectoryPath}\"") { UseShellExecute = true });
    }
}
