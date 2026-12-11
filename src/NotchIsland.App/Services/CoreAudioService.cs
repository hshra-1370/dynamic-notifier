using System.Diagnostics;
using System.Runtime.InteropServices;
using NotchIsland.App.Interop;

namespace NotchIsland.App.Services;

/// <summary>
/// Manages Windows CoreAudio (WASAPI) master volume, global capture mute across all microphones,
/// and active microphone capture session detection.
/// </summary>
public sealed class CoreAudioService : IDisposable
{
    private readonly Guid _selfContext = new("91C73E70-55D2-4A43-B44D-10C8B69D2100");
    private readonly object _gate = new();

    private CoreAudioInterop.IMMDeviceEnumerator? _enumerator;
    private CoreAudioInterop.IMMDevice? _renderDevice;
    private CoreAudioInterop.IAudioEndpointVolume? _renderVolume;
    private VolumeCallback? _renderCallback;
    private bool _disposed;

    public event EventHandler<(int Percent, bool IsMuted, bool FromExternal)>? SpeakerVolumeChanged;
    public event EventHandler<bool>? MicMuteChanged;

    public void Initialize()
    {
        lock (_gate)
        {
            if (_disposed || _enumerator is not null)
            {
                return;
            }

            try
            {
                _enumerator = (CoreAudioInterop.IMMDeviceEnumerator)new CoreAudioInterop.MMDeviceEnumeratorComObject();
                BindDefaultRenderEndpoint();
            }
            catch
            {
            }
        }
    }

    public (int Percent, bool IsMuted) GetSpeakerState()
    {
        lock (_gate)
        {
            EnsureRenderEndpoint();
            if (_renderVolume is null)
            {
                return (50, false);
            }

            try
            {
                _renderVolume.GetMasterVolumeLevelScalar(out var scalar);
                _renderVolume.GetMute(out var muted);
                return ((int)Math.Clamp(Math.Round(scalar * 100f), 0, 100), muted);
            }
            catch
            {
                return (50, false);
            }
        }
    }

    public void SetSpeakerVolume(int percent, bool triggerExternalFlyout = false)
    {
        var clamped = Math.Clamp(percent, 0, 100);
        lock (_gate)
        {
            EnsureRenderEndpoint();
            if (_renderVolume is null)
            {
                return;
            }

            try
            {
                var ctx = triggerExternalFlyout ? Guid.Empty : _selfContext;
                _renderVolume.SetMasterVolumeLevelScalar(clamped / 100f, ref ctx);
                if (clamped > 0 && _renderVolume.GetMute(out var muted) == 0 && muted)
                {
                    _renderVolume.SetMute(false, ref ctx);
                }
            }
            catch
            {
            }
        }
    }

    public void StepSpeakerVolume(int deltaPercent)
    {
        var (current, _) = GetSpeakerState();
        SetSpeakerVolume(current + deltaPercent, triggerExternalFlyout: true);
    }

    public bool ToggleSpeakerMute(bool triggerExternalFlyout = false)
    {
        lock (_gate)
        {
            EnsureRenderEndpoint();
            if (_renderVolume is null)
            {
                return false;
            }

            try
            {
                _renderVolume.GetMute(out var current);
                var next = !current;
                var ctx = triggerExternalFlyout ? Guid.Empty : _selfContext;
                _renderVolume.SetMute(next, ref ctx);
                return next;
            }
            catch
            {
                return false;
            }
        }
    }

    public (int Percent, bool IsMuted, bool HasMicrophone) GetMicState()
    {
        lock (_gate)
        {
            if (_enumerator is null)
            {
                Initialize();
            }

            if (_enumerator is null)
            {
                return (100, false, false);
            }

            try
            {
                var hr = _enumerator.GetDefaultAudioEndpoint(
                    CoreAudioInterop.EDataFlow.eCapture,
                    CoreAudioInterop.ERole.eCommunications,
                    out var defaultMic);

                if (hr != 0 || defaultMic is null)
                {
                    hr = _enumerator.GetDefaultAudioEndpoint(
                        CoreAudioInterop.EDataFlow.eCapture,
                        CoreAudioInterop.ERole.eConsole,
                        out defaultMic);
                }

                if (hr != 0 || defaultMic is null)
                {
                    return (100, false, false);
                }

                try
                {
                    var iid = CoreAudioInterop.IID_IAudioEndpointVolume;
                    if (defaultMic.Activate(ref iid, CoreAudioInterop.CLSCTX_ALL, IntPtr.Zero, out var obj) == 0 &&
                        obj is CoreAudioInterop.IAudioEndpointVolume vol)
                    {
                        try
                        {
                            vol.GetMasterVolumeLevelScalar(out var scalar);
                            vol.GetMute(out var muted);
                            return ((int)Math.Clamp(Math.Round(scalar * 100f), 0, 100), muted, true);
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(vol);
                        }
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(defaultMic);
                }
            }
            catch
            {
            }

            return (100, false, false);
        }
    }

    public bool ToggleGlobalMicMute()
    {
        var (_, currentMuted, _) = GetMicState();
        var nextMuted = !currentMuted;
        SetGlobalMicMute(nextMuted);
        return nextMuted;
    }

    public void SetGlobalMicMute(bool mute)
    {
        lock (_gate)
        {
            if (_enumerator is null)
            {
                Initialize();
            }

            if (_enumerator is null)
            {
                return;
            }

            try
            {
                if (_enumerator.EnumAudioEndpoints(
                        CoreAudioInterop.EDataFlow.eCapture,
                        CoreAudioInterop.DEVICE_STATE_ACTIVE,
                        out var collection) != 0 || collection is null)
                {
                    return;
                }

                try
                {
                    collection.GetCount(out var count);
                    var ctx = _selfContext;
                    var iid = CoreAudioInterop.IID_IAudioEndpointVolume;

                    for (uint i = 0; i < count; i++)
                    {
                        if (collection.Item(i, out var dev) != 0 || dev is null)
                        {
                            continue;
                        }

                        try
                        {
                            if (dev.Activate(ref iid, CoreAudioInterop.CLSCTX_ALL, IntPtr.Zero, out var obj) == 0 &&
                                obj is CoreAudioInterop.IAudioEndpointVolume vol)
                            {
                                try
                                {
                                    vol.SetMute(mute, ref ctx);
                                }
                                finally
                                {
                                    Marshal.ReleaseComObject(vol);
                                }
                            }
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(dev);
                        }
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(collection);
                }
            }
            catch
            {
            }
        }

        MicMuteChanged?.Invoke(this, mute);
    }

    public void SetMicVolume(int percent)
    {
        var clamped = Math.Clamp(percent, 0, 100);
        lock (_gate)
        {
            if (_enumerator is null)
            {
                Initialize();
            }

            if (_enumerator is null)
            {
                return;
            }

            try
            {
                if (_enumerator.GetDefaultAudioEndpoint(
                        CoreAudioInterop.EDataFlow.eCapture,
                        CoreAudioInterop.ERole.eCommunications,
                        out var dev) == 0 && dev is not null)
                {
                    try
                    {
                        var iid = CoreAudioInterop.IID_IAudioEndpointVolume;
                        if (dev.Activate(ref iid, CoreAudioInterop.CLSCTX_ALL, IntPtr.Zero, out var obj) == 0 &&
                            obj is CoreAudioInterop.IAudioEndpointVolume vol)
                        {
                            try
                            {
                                var ctx = _selfContext;
                                vol.SetMasterVolumeLevelScalar(clamped / 100f, ref ctx);
                            }
                            finally
                            {
                                Marshal.ReleaseComObject(vol);
                            }
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(dev);
                    }
                }
            }
            catch
            {
            }
        }
    }

    public IReadOnlyList<string> GetActiveCaptureSessionProcessNames()
    {
        var results = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock (_gate)
        {
            if (_enumerator is null)
            {
                return Array.Empty<string>();
            }

            try
            {
                if (_enumerator.EnumAudioEndpoints(
                        CoreAudioInterop.EDataFlow.eCapture,
                        CoreAudioInterop.DEVICE_STATE_ACTIVE,
                        out var collection) != 0 || collection is null)
                {
                    return Array.Empty<string>();
                }

                try
                {
                    collection.GetCount(out var count);
                    var iid = CoreAudioInterop.IID_IAudioSessionManager2;
                    for (uint i = 0; i < count; i++)
                    {
                        if (collection.Item(i, out var dev) != 0 || dev is null)
                        {
                            continue;
                        }

                        try
                        {
                            if (dev.Activate(ref iid, CoreAudioInterop.CLSCTX_ALL, IntPtr.Zero, out var mgrObj) != 0 ||
                                mgrObj is not CoreAudioInterop.IAudioSessionManager2 mgr)
                            {
                                continue;
                            }

                            try
                            {
                                if (mgr.GetSessionEnumerator(out var sessionEnum) != 0 || sessionEnum is null)
                                {
                                    continue;
                                }

                                try
                                {
                                    sessionEnum.GetCount(out var sessionCount);
                                    for (var s = 0; s < sessionCount; s++)
                                    {
                                        if (sessionEnum.GetSession(s, out var ctrl) != 0 || ctrl is null)
                                        {
                                            continue;
                                        }

                                        try
                                        {
                                            if (ctrl.GetState(out var state) == 0 &&
                                                state == CoreAudioInterop.AudioSessionState.Active &&
                                                ctrl is CoreAudioInterop.IAudioSessionControl2 ctrl2 &&
                                                ctrl2.GetProcessId(out var pid) == 0 &&
                                                pid != 0)
                                            {
                                                try
                                                {
                                                    using var proc = Process.GetProcessById((int)pid);
                                                    if (!string.IsNullOrWhiteSpace(proc.ProcessName))
                                                    {
                                                        results.Add(proc.ProcessName);
                                                    }
                                                }
                                                catch
                                                {
                                                }
                                            }
                                        }
                                        finally
                                        {
                                            Marshal.ReleaseComObject(ctrl);
                                        }
                                    }
                                }
                                finally
                                {
                                    Marshal.ReleaseComObject(sessionEnum);
                                }
                            }
                            finally
                            {
                                Marshal.ReleaseComObject(mgr);
                            }
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(dev);
                        }
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(collection);
                }
            }
            catch
            {
            }
        }

        return results.ToList();
    }

    private void EnsureRenderEndpoint()
    {
        if (_enumerator is null)
        {
            Initialize();
        }
        if (_renderVolume is null && _enumerator is not null)
        {
            BindDefaultRenderEndpoint();
        }
    }

    private void BindDefaultRenderEndpoint()
    {
        if (_enumerator is null)
        {
            return;
        }

        try
        {
            if (_enumerator.GetDefaultAudioEndpoint(
                    CoreAudioInterop.EDataFlow.eRender,
                    CoreAudioInterop.ERole.eMultimedia,
                    out var dev) != 0 || dev is null)
            {
                return;
            }

            var iid = CoreAudioInterop.IID_IAudioEndpointVolume;
            if (dev.Activate(ref iid, CoreAudioInterop.CLSCTX_ALL, IntPtr.Zero, out var obj) == 0 &&
                obj is CoreAudioInterop.IAudioEndpointVolume vol)
            {
                _renderDevice = dev;
                _renderVolume = vol;
                _renderCallback = new VolumeCallback(OnRenderVolumeNotify);
                _renderVolume.RegisterControlChangeNotify(_renderCallback);
            }
            else
            {
                Marshal.ReleaseComObject(dev);
            }
        }
        catch
        {
        }
    }

    private void OnRenderVolumeNotify(CoreAudioInterop.AUDIO_VOLUME_NOTIFICATION_DATA data)
    {
        var pct = (int)Math.Clamp(Math.Round(data.fMasterVolume * 100f), 0, 100);
        var fromExternal = data.guidEventContext != _selfContext;
        SpeakerVolumeChanged?.Invoke(this, (pct, data.bMuted, fromExternal));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            try
            {
                if (_renderVolume is not null && _renderCallback is not null)
                {
                    _renderVolume.UnregisterControlChangeNotify(_renderCallback);
                }
            }
            catch
            {
            }

            if (_renderVolume is not null)
            {
                Marshal.ReleaseComObject(_renderVolume);
                _renderVolume = null;
            }

            if (_renderDevice is not null)
            {
                Marshal.ReleaseComObject(_renderDevice);
                _renderDevice = null;
            }

            if (_enumerator is not null)
            {
                Marshal.ReleaseComObject(_enumerator);
                _enumerator = null;
            }

            _renderCallback = null;
        }
    }

    [ComVisible(true)]
    private sealed class VolumeCallback(Action<CoreAudioInterop.AUDIO_VOLUME_NOTIFICATION_DATA> onNotify)
        : CoreAudioInterop.IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr pNotifyData)
        {
            if (pNotifyData != IntPtr.Zero)
            {
                var data = Marshal.PtrToStructure<CoreAudioInterop.AUDIO_VOLUME_NOTIFICATION_DATA>(pNotifyData);
                onNotify(data);
            }
            return 0;
        }
    }
}
