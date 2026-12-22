using NAudio.CoreAudioApi;

namespace licinm.Services;

public readonly record struct AudioObservation(
    bool EndpointFound,
    bool EndpointActive,
    float Peak,
    bool LoopbackFound,
    bool LoopbackActive,
    bool LoopbackMuted,
    string? OutputName);

public sealed class AudioEndpointObserver : IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private bool _disposed;

    public AudioObservation Observe(string? deviceName)
    {
        if (_disposed) return default;
        try
        {
            if (!TryFindLoopback(deviceName, out var muted, out var loopbackActive, out var outputName, out var outputPeak))
                return new AudioObservation(false, false, 0, false, false, false, null);

            return new AudioObservation(true, true, outputPeak, true, loopbackActive, muted, outputName);
        }
        catch (Exception ex)
        {
            Log.Write("Audio observation error: " + ex.Message);
            return default;
        }
    }

    public bool TrySetLoopbackMute(string? deviceName, bool mute)
    {
        if (_disposed) return false;
        try
        {
            foreach (var render in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (render)
                {
                    if (!TryMatch(render, deviceName, out _, out _)) continue;
                    var sessions = render.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        var session = sessions[i];
                        try
                        {
                            if (!IsTargetLoopback(session, deviceName, out _)) continue;
                            session.SimpleAudioVolume.Mute = mute;
                            return true;
                        }
                        catch (Exception ex)
                        {
                            Log.Write("Loopback volume update error: " + ex.Message);
                        }
                        finally
                        {
                            session.Dispose();
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("Loopback volume scan error: " + ex.Message);
        }
        return false;
    }

    private bool TryFindLoopback(string? deviceName, out bool muted, out bool loopbackActive, out string? outputName, out float outputPeak)
    {
        muted = false;
        loopbackActive = false;
        outputName = null;
        outputPeak = 0;
        foreach (var render in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (render)
            {
                if (!TryMatch(render, deviceName, out var isMuted, out var active)) continue;
                muted = isMuted;
                loopbackActive = active;
                outputName = render.FriendlyName;
                // The svchost receiver session and its auxiliary endpoint report a fixed placeholder peak.
                // The render endpoint's meter follows the samples actually reaching the output device.
                var value = render.AudioMeterInformation.MasterPeakValue;
                if (float.IsFinite(value)) outputPeak = Math.Clamp(value, 0f, 1f);
                return true;
            }
        }
        return false;
    }

    private static bool TryMatch(MMDevice render, string? deviceName, out bool muted, out bool active)
    {
        muted = false;
        active = false;
        try
        {
            var sessions = render.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                try
                {
                    if (!IsTargetLoopback(session, deviceName, out var volume)) continue;
                    muted = volume.Mute;
                    active = session.State.ToString().Equals("AudioSessionStateActive", StringComparison.OrdinalIgnoreCase);
                    return true;
                }
                catch
                {
                    // Individual sessions can disappear while the mixer is being read.
                }
                finally
                {
                    session.Dispose();
                }
            }
        }
        catch
        {
            // A render endpoint can be re-enumerated between ticks.
        }
        return false;
    }

    private static bool IsTargetLoopback(AudioSessionControl session, string? deviceName, out SimpleAudioVolume volume)
    {
        volume = null!;
        string identifier;
        string displayName;
        try
        {
            identifier = session.GetSessionIdentifier;
            displayName = session.DisplayName ?? "";
        }
        catch
        {
            return false;
        }

        if (string.IsNullOrEmpty(identifier) || !displayName.Contains("A2DP SNK", StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrWhiteSpace(deviceName) && !displayName.Contains(deviceName, StringComparison.OrdinalIgnoreCase)) return false;

        var marker = identifier.LastIndexOf("%b", StringComparison.OrdinalIgnoreCase);
        if (marker < 0 || marker + 2 >= identifier.Length) return false;
        var tail = identifier[(marker + 2)..];
        var end = tail.IndexOf('}');
        if (!tail.StartsWith('{') || end < 2) return false;
        var guid = tail[..(end + 1)];
        if (guid.Equals("{00000000-0000-0000-0000-000000000000}", StringComparison.OrdinalIgnoreCase)) return false;

        volume = session.SimpleAudioVolume;
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _enumerator.Dispose(); } catch { }
    }
}
