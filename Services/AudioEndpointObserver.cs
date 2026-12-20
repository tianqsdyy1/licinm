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
    private MMDevice? _capture;
    private string? _captureId;
    private bool _disposed;

    public AudioObservation Observe(string? deviceName)
    {
        if (_disposed) return default;
        try
        {
            if (!TryFindLoopback(deviceName, out var captureId, out var muted, out var loopbackActive, out var outputName))
                return new AudioObservation(false, false, 0, false, false, false, null);

            if (_capture == null || !string.Equals(_captureId, captureId, StringComparison.OrdinalIgnoreCase))
            {
                ReleaseCapture();
                _capture = _enumerator.GetDevice(captureId);
                _captureId = captureId;
            }

            var state = _capture.State;
            var active = state == DeviceState.Active;
            float peak = 0;
            if (active)
            {
                var value = _capture.AudioMeterInformation.MasterPeakValue;
                if (float.IsFinite(value)) peak = Math.Clamp(value, 0f, 1f);
            }
            return new AudioObservation(true, active, peak, true, loopbackActive, muted, outputName);
        }
        catch (Exception ex)
        {
            Log.Write("Audio observation error: " + ex.Message);
            ReleaseCapture();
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
                    if (!TryMatch(render, deviceName, out _, out _, out _)) continue;
                    var sessions = render.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        var session = sessions[i];
                        try
                        {
                            if (!IsTargetLoopback(session, deviceName, out _, out _)) continue;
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

    private bool TryFindLoopback(string? deviceName, out string captureId, out bool muted, out bool loopbackActive, out string? outputName)
    {
        captureId = "";
        muted = false;
        loopbackActive = false;
        outputName = null;
        foreach (var render in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (render)
            {
                if (!TryMatch(render, deviceName, out var id, out var isMuted, out var active)) continue;
                captureId = id;
                muted = isMuted;
                loopbackActive = active;
                outputName = render.FriendlyName;
                return true;
            }
        }
        return false;
    }

    private static bool TryMatch(MMDevice render, string? deviceName, out string captureId, out bool muted, out bool active)
    {
        captureId = "";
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
                    if (!IsTargetLoopback(session, deviceName, out var id, out var volume)) continue;
                    muted = volume.Mute;
                    active = session.State.ToString().Equals("AudioSessionStateActive", StringComparison.OrdinalIgnoreCase);
                    captureId = id;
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

    private static bool IsTargetLoopback(AudioSessionControl session, string? deviceName, out string captureId, out SimpleAudioVolume volume)
    {
        captureId = "";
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

        captureId = "{0.0.1.00000000}." + guid.ToLowerInvariant();
        volume = session.SimpleAudioVolume;
        return true;
    }

    public void ReleaseActiveResources()
    {
        if (_disposed) return;
        ReleaseCapture();
    }

    private void ReleaseCapture()
    {
        try { _capture?.Dispose(); } catch { }
        _capture = null;
        _captureId = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseCapture();
        try { _enumerator.Dispose(); } catch { }
    }
}
