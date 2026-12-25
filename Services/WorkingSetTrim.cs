using System.Diagnostics;
using System.Runtime.InteropServices;

namespace licinm.Services;

internal static class WorkingSetTrim
{
    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(IntPtr process);

    public static bool TrimNow()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return EmptyWorkingSet(process.Handle);
        }
        catch
        {
            return false;
        }
    }

    public static IDisposable BeginStartupGuard()
    {
        var guard = new StartupGuard();
        guard.Start();
        return guard;
    }

    private sealed class StartupGuard : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();

        public void Start() => _ = GuardAsync();

        private async Task GuardAsync()
        {
            try
            {
                for (int i = 0; i < 32; i++)
                {
                    TrimNow();
                    await Task.Delay(150, _stop.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        public void Dispose()
        {
            _stop.Cancel();
            _stop.Dispose();
        }
    }
}
