using System.Runtime.InteropServices;

namespace licinm.Services;

internal readonly record struct UserActivitySnapshot(uint LastInputTick, TimeSpan Idle);

internal static class UserActivityWatch
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    public static bool TryRead(out UserActivitySnapshot snapshot)
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info))
        {
            snapshot = default;
            return false;
        }
        uint elapsed = unchecked((uint)Environment.TickCount - info.Time);
        snapshot = new UserActivitySnapshot(info.Time, TimeSpan.FromMilliseconds(elapsed));
        return true;
    }
}

internal sealed class ReturnWatchPolicy
{
    public const double QuietSeconds = 12;
    private uint _lastInputTick;
    private bool _sawQuiet;
    private bool _armed;

    public void Arm(UserActivitySnapshot snapshot)
    {
        _lastInputTick = snapshot.LastInputTick;
        _sawQuiet = snapshot.Idle.TotalSeconds >= QuietSeconds;
        _armed = true;
    }

    public void Disarm() => _armed = false;

    // A deliberate return needs a quiet gap before the new input. Continuous input
    // means the user is still at the computer, not coming back to it.
    public bool Observe(UserActivitySnapshot snapshot)
    {
        if (!_armed) return false;
        if (!_sawQuiet)
        {
            _lastInputTick = snapshot.LastInputTick;
            _sawQuiet = snapshot.Idle.TotalSeconds >= QuietSeconds;
            return false;
        }
        if (snapshot.LastInputTick == _lastInputTick) return false;
        _armed = false;
        return true;
    }
}
