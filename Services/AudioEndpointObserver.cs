using System.Runtime.InteropServices;

namespace licinm.Services;

public readonly record struct AudioObservation(
    bool EndpointFound,
    bool EndpointActive,
    float Peak,
    bool LoopbackFound,
    bool LoopbackActive,
    bool LoopbackMuted,
    string? OutputName);

// 直接调用 Core Audio COM 的虚函数表。以前使用的 NAudio 包装对象每次轮询都会缓存新的
// 原生接口，只能等终结器回收，导致接收通道打开期间内存和句柄持续攀升。
// 这里每次调用取得的接口都会当场释放。
public sealed class AudioEndpointObserver : IDisposable
{
    private const int ClsCtxAll = 23;
    private const int RenderFlow = 0;
    private const int ActiveState = 1;
    private const int SessionStateActive = 1;
    private const ushort VtLpwstr = 31;

    private static readonly Guid ClsidMmDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidAudioMeterInformation = new("C02216F6-8C67-4B5B-9D00-D008E73E0064");
    private static readonly Guid IidAudioSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
    private static readonly PropertyKey FriendlyNameKey = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);

    private readonly object _gate = new();
    private IMMDeviceEnumerator? _enumerator;
    private bool _disposed;

    public AudioObservation Observe(string? deviceName)
    {
        lock (_gate)
        {
            if (_disposed) return default;
            try
            {
                var devices = EnumerateActiveRender(out int count);
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        object? raw = null;
                        try
                        {
                            if (devices.Item(i, out raw) < 0 || raw is not IMMDevice device) continue;
                            if (!TryMatch(device, deviceName, out bool muted, out bool active, out ISimpleAudioVolume? _, false)) continue;
                            return new AudioObservation(true, true, ReadPeak(device), true, active, muted, ReadFriendlyName(device));
                        }
                        finally
                        {
                            Release(raw);
                        }
                    }
                }
                finally
                {
                    Release(devices);
                }
                return new AudioObservation(false, false, 0, false, false, false, null);
            }
            catch (Exception ex)
            {
                Log.Write("Audio observation error: " + ex.Message);
                return default;
            }
        }
    }

    public bool TrySetLoopbackMute(string? deviceName, bool mute)
    {
        lock (_gate)
        {
            if (_disposed) return false;
            try
            {
                var devices = EnumerateActiveRender(out int count);
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        object? raw = null;
                        try
                        {
                            if (devices.Item(i, out raw) < 0 || raw is not IMMDevice device) continue;
                            if (!TryMatch(device, deviceName, out _, out _, out var volume, true) || volume == null) continue;
                            try
                            {
                                Guid context = Guid.Empty;
                                int hr = volume.SetMute(mute ? 1 : 0, ref context);
                                if (hr < 0) continue;
                                return true;
                            }
                            finally
                            {
                                Release(volume);
                            }
                        }
                        finally
                        {
                            Release(raw);
                        }
                    }
                }
                finally
                {
                    Release(devices);
                }
            }
            catch (Exception ex)
            {
                Log.Write("Loopback volume scan error: " + ex.Message);
            }
            return false;
        }
    }

    private IMMDeviceCollection EnumerateActiveRender(out int count)
    {
        int hr;
        if (_enumerator == null)
        {
            Guid clsid = ClsidMmDeviceEnumerator;
            Guid iid = typeof(IMMDeviceEnumerator).GUID;
            hr = CoCreateInstance(in clsid, IntPtr.Zero, ClsCtxAll, in iid, out object raw);
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            _enumerator = (IMMDeviceEnumerator)raw;
        }
        hr = _enumerator.EnumAudioEndpoints(RenderFlow, ActiveState, out IMMDeviceCollection devices);
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
        hr = devices.GetCount(out count);
        if (hr < 0)
        {
            Release(devices);
            Marshal.ThrowExceptionForHR(hr);
        }
        return devices;
    }

    private static bool TryMatch(IMMDevice device, string? deviceName, out bool muted, out bool active, out ISimpleAudioVolume? targetVolume, bool needVolume)
    {
        muted = false;
        active = false;
        targetVolume = null;
        object? managerRaw = null;
        object? sessionsRaw = null;
        try
        {
            int hr = device.Activate(in IidAudioSessionManager2, ClsCtxAll, IntPtr.Zero, out managerRaw);
            if (hr < 0 || managerRaw is not IAudioSessionManager2 manager) return false;
            hr = manager.GetSessionEnumerator(out sessionsRaw);
            if (hr < 0 || sessionsRaw is not IAudioSessionEnumerator sessions) return false;
            hr = sessions.GetCount(out int count);
            if (hr < 0) return false;
            for (int i = 0; i < count; i++)
            {
                object? sessionRaw = null;
                try
                {
                    if (sessions.GetSession(i, out sessionRaw) < 0 || sessionRaw is not IAudioSessionControl2 session) continue;
                    if (session.GetDisplayName(out string? displayName) < 0 || string.IsNullOrEmpty(displayName)) continue;
                    if (!displayName.Contains("A2DP SNK", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.IsNullOrWhiteSpace(deviceName) && !displayName.Contains(deviceName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (session.GetSessionIdentifier(out string? identifier) < 0 || string.IsNullOrEmpty(identifier)) continue;
                    int marker = identifier.LastIndexOf("%b", StringComparison.OrdinalIgnoreCase);
                    if (marker < 0 || marker + 2 >= identifier.Length) continue;
                    string tail = identifier[(marker + 2)..];
                    int end = tail.IndexOf('}');
                    if (!tail.StartsWith('{') || end < 2) continue;
                    string guid = tail[..(end + 1)];
                    if (guid.Equals("{00000000-0000-0000-0000-000000000000}", StringComparison.OrdinalIgnoreCase)) continue;

                    if (session.GetState(out int state) < 0) continue;
                    active = state == SessionStateActive;
                    ISimpleAudioVolume? volume = session as ISimpleAudioVolume;
                    if (volume == null) continue;
                    if (volume.GetMute(out int isMuted) < 0) continue;
                    muted = isMuted != 0;
                    if (needVolume)
                    {
                        targetVolume = volume;
                        sessionRaw = null;
                    }
                    return true;
                }
                finally
                {
                    Release(sessionRaw);
                }
            }
        }
        finally
        {
            Release(sessionsRaw);
            Release(managerRaw);
        }
        return false;
    }

    private static float ReadPeak(IMMDevice device)
    {
        object? raw = null;
        try
        {
            if (device.Activate(in IidAudioMeterInformation, ClsCtxAll, IntPtr.Zero, out raw) < 0 || raw is not IAudioMeterInformation meter) return 0;
            if (meter.GetPeakValue(out float value) < 0 || !float.IsFinite(value)) return 0;
            return Math.Clamp(value, 0f, 1f);
        }
        finally
        {
            Release(raw);
        }
    }

    private static string? ReadFriendlyName(IMMDevice device)
    {
        object? storeRaw = null;
        try
        {
            if (device.OpenPropertyStore(0, out storeRaw) < 0 || storeRaw is not IPropertyStore store) return null;
            PropertyKey key = FriendlyNameKey;
            PropVariant value = default;
            if (store.GetValue(in key, out value) < 0) return null;
            try
            {
                return value.vt == VtLpwstr && value.ptr != IntPtr.Zero ? Marshal.PtrToStringUni(value.ptr) : null;
            }
            finally
            {
                PropVariantClear(ref value);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            Release(storeRaw);
        }
    }

    private static void Release(object? value)
    {
        if (value == null || !Marshal.IsComObject(value)) return;
        try { Marshal.ReleaseComObject(value); } catch { }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            Release(_enumerator);
            _enumerator = null;
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(in Guid rclsid, IntPtr pUnkOuter, int dwClsContext, in Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(Guid formatId, uint propertyId)
    {
        public readonly Guid formatId = formatId;
        public readonly uint propertyId = propertyId;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr ptr;
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, [MarshalAs(UnmanagedType.Interface)] out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, [MarshalAs(UnmanagedType.Interface)] out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Interface)] out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, [MarshalAs(UnmanagedType.IUnknown)] out object device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(in Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(int access, [MarshalAs(UnmanagedType.IUnknown)] out object properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(in PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(in PropertyKey key, in PropVariant value);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(in Guid sessionId, int streamFlags, [MarshalAs(UnmanagedType.IUnknown)] out object session);
        [PreserveSig] int GetSimpleAudioVolume(in Guid sessionId, int streamFlags, [MarshalAs(UnmanagedType.IUnknown)] out object volume);
        [PreserveSig] int GetSessionEnumerator([MarshalAs(UnmanagedType.IUnknown)] out object sessions);
        [PreserveSig] int RegisterSessionNotification(IntPtr notification);
        [PreserveSig] int UnregisterSessionNotification(IntPtr notification);
        [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr notification);
        [PreserveSig] int UnregisterDuckNotification(IntPtr id);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string? name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, in Guid context);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string? path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, in Guid context);
        [PreserveSig] int GetGroupingParam(out Guid grouping);
        [PreserveSig] int SetGroupingParam(in Guid grouping, in Guid context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string? id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string? id);
        [PreserveSig] int GetProcessId(out uint processId);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute(int mute, ref Guid context);
        [PreserveSig] int GetMute(out int mute);
    }
}
