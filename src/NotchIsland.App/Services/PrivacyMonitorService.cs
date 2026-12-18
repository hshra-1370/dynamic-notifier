using System.Runtime.InteropServices;
using Microsoft.Win32;
using NotchIsland.App.Interop;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;

namespace NotchIsland.App.Services;

/// <summary>
/// Tracks live microphone, camera, and screen capture activity across Windows apps
/// via CapabilityAccessManager registry state, active CoreAudio capture sessions, and call timer.
/// </summary>
public sealed class PrivacyMonitorService : IDisposable
{
    private const string MicConsentKey = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
    private const string CamConsentKey = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam";
    private const string GraphicsCaptureConsentKey = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\graphicsCaptureProgrammatic";
    private const string GraphicsCaptureBorderlessConsentKey = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\graphicsCaptureWithoutBorder";

    private readonly CoreAudioService _audioService;
    private readonly PrivacyHoldTracker _holdTracker = new(TimeSpan.FromSeconds(7));
    private readonly object _sync = new();
    private readonly FileSystemWatcher? _screenshotWatcher;
    private DateTimeOffset? _micSessionStartedAt;
    private TimeSpan _lastActiveCallDuration = TimeSpan.Zero;
    private bool _disposed;

    public PrivacyMonitorService(CoreAudioService audioService, bool enableScreenshotWatcher = false)
    {
        _audioService = audioService;
        if (enableScreenshotWatcher)
        {
            _screenshotWatcher = TryStartScreenshotWatcher();
        }
    }

    public event EventHandler<PrivacyStatusInfo>? PrivacyChanged;

    public PrivacyStatusInfo Current { get; private set; } = PrivacyStatusInfo.Idle;

    public bool IsOwnCameraMirrorActive { get; set; }

    public bool IsOwnScreenRecordingActive { get; set; }

    public void RecordScreenActivity(string appName)
    {
        lock (_sync)
        {
            _holdTracker.RecordActivity(PrivacyChannel.Screen, appName, DateTimeOffset.UtcNow);
        }
    }

    public PrivacyStatusInfo Refresh()
    {
        PrivacyStatusInfo next;
        bool changed;

        lock (_sync)
        {
            if (_disposed)
            {
                return Current;
            }

            var now = DateTimeOffset.UtcNow;
            var (runningProcesses, hasVisibleSnippingTool) = GetRunningProcessState();

            var activeMicApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectActiveConsentApps(
                MicConsentKey,
                PrivacyChannel.Microphone,
                activeMicApps,
                runningProcesses,
                excludeSelf: true,
                now);
            foreach (var procName in _audioService.GetActiveCaptureSessionProcessNames())
            {
                if (!procName.Equals("DynamicNotifier", StringComparison.OrdinalIgnoreCase) &&
                    !procName.Equals("NotchIsland", StringComparison.OrdinalIgnoreCase))
                {
                    activeMicApps.Add(PrivacyStatusFormatter.FormatFriendlyAppName(procName));
                }
            }

            var activeCamApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectActiveConsentApps(
                CamConsentKey,
                PrivacyChannel.Camera,
                activeCamApps,
                runningProcesses,
                excludeSelf: !IsOwnCameraMirrorActive,
                now);
            if (IsOwnCameraMirrorActive)
            {
                activeCamApps.Add("DynamicNotifier Mirror");
            }

            var activeScreenApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectActiveConsentApps(
                GraphicsCaptureConsentKey,
                PrivacyChannel.Screen,
                activeScreenApps,
                runningProcesses,
                excludeSelf: !IsOwnScreenRecordingActive,
                now);
            CollectActiveConsentApps(
                GraphicsCaptureBorderlessConsentKey,
                PrivacyChannel.Screen,
                activeScreenApps,
                runningProcesses,
                excludeSelf: !IsOwnScreenRecordingActive,
                now);
            // ScreenClippingHost only runs while the Windows Win+Shift+S snip overlay is actively capturing;
            // SnippingTool.exe sits resident with MainWindowHandle == 0 until an interactive capture window opens.
            if (runningProcesses.Contains("ScreenClippingHost") || hasVisibleSnippingTool)
            {
                activeScreenApps.Add("Snipping Tool");
            }
            if (IsOwnScreenRecordingActive)
            {
                activeScreenApps.Add("DynamicNotifier Recorder");
            }

            var (heldMicApps, heldCamApps, heldScreenApps) = _holdTracker.Resolve(
                activeMicApps,
                activeCamApps,
                activeScreenApps,
                now);

            if (activeMicApps.Count > 0)
            {
                _micSessionStartedAt ??= now;
                _lastActiveCallDuration = now - _micSessionStartedAt.Value;
            }
            else if (heldMicApps.Count == 0)
            {
                _micSessionStartedAt = null;
                _lastActiveCallDuration = TimeSpan.Zero;
            }

            next = new PrivacyStatusInfo(
                IsMicInUse: heldMicApps.Count > 0,
                IsCameraInUse: heldCamApps.Count > 0,
                IsScreenCaptureInUse: heldScreenApps.Count > 0,
                MicApps: heldMicApps,
                CameraApps: heldCamApps,
                ScreenApps: heldScreenApps,
                CallDuration: _lastActiveCallDuration);

            changed =
                Current.IsMicInUse != next.IsMicInUse ||
                Current.IsCameraInUse != next.IsCameraInUse ||
                Current.IsScreenCaptureInUse != next.IsScreenCaptureInUse ||
                !Current.MicApps.SequenceEqual(next.MicApps) ||
                !Current.CameraApps.SequenceEqual(next.CameraApps) ||
                !Current.ScreenApps.SequenceEqual(next.ScreenApps) ||
                (next.IsMicInUse && (int)Current.CallDuration.TotalSeconds != (int)next.CallDuration.TotalSeconds);

            Current = next;
        }

        if (changed)
        {
            PrivacyChanged?.Invoke(this, next);
        }

        return next;
    }

    private static readonly int ProcessEntry32Size = Marshal.SizeOf<Win32Native.PROCESSENTRY32W>();

    private static (HashSet<string> Names, bool HasVisibleSnippingTool) GetRunningProcessState()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<uint>? snippingToolPids = null;

        var snapshot = Win32Native.CreateToolhelp32Snapshot(Win32Native.TH32CS_SNAPPROCESS, 0);
        if (snapshot != IntPtr.Zero && snapshot != Win32Native.INVALID_HANDLE_VALUE)
        {
            try
            {
                var entry = new Win32Native.PROCESSENTRY32W { dwSize = (uint)ProcessEntry32Size };
                if (Win32Native.Process32FirstW(snapshot, ref entry))
                {
                    do
                    {
                        var exe = entry.szExeFile;
                        if (string.IsNullOrWhiteSpace(exe))
                        {
                            continue;
                        }

                        var baseName = Path.GetFileNameWithoutExtension(exe);
                        if (!string.IsNullOrWhiteSpace(baseName))
                        {
                            names.Add(baseName);
                            if (baseName.Equals("SnippingTool", StringComparison.OrdinalIgnoreCase))
                            {
                                snippingToolPids ??= new List<uint>(2);
                                snippingToolPids.Add(entry.th32ProcessID);
                            }
                        }
                    }
                    while (Win32Native.Process32NextW(snapshot, ref entry));
                }
            }
            catch
            {
            }
            finally
            {
                Win32Native.CloseHandle(snapshot);
            }
        }

        var hasVisibleSnippingTool = false;
        if (snippingToolPids is not null && snippingToolPids.Count > 0)
        {
            Win32Native.EnumWindows((hwnd, _) =>
            {
                if (!Win32Native.IsWindowVisible(hwnd))
                {
                    return true;
                }

                Win32Native.GetWindowThreadProcessId(hwnd, out var pid);
                if (snippingToolPids.Contains(pid))
                {
                    hasVisibleSnippingTool = true;
                    return false;
                }

                return true;
            }, IntPtr.Zero);
        }

        return (names, hasVisibleSnippingTool);
    }

    private FileSystemWatcher? TryStartScreenshotWatcher()
    {
        try
        {
            var picturesDir = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (string.IsNullOrWhiteSpace(picturesDir))
            {
                return null;
            }

            var screenshotsDir = Path.Combine(picturesDir, "Screenshots");
            if (!Directory.Exists(screenshotsDir))
            {
                return null;
            }

            var watcher = new FileSystemWatcher(screenshotsDir)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime,
                EnableRaisingEvents = true
            };
            watcher.Created += OnScreenshotFileDetected;
            watcher.Renamed += (_, e) => OnScreenshotFileDetected(this, e);
            return watcher;
        }
        catch
        {
            return null;
        }
    }

    private void OnScreenshotFileDetected(object sender, FileSystemEventArgs e)
    {
        if (_disposed || string.IsNullOrWhiteSpace(e.Name))
        {
            return;
        }

        var ext = Path.GetExtension(e.Name);
        if (!ext.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        RecordScreenActivity(PrivacyStatusFormatter.InferScreenshotSourceFromFileName(e.Name));
        Refresh();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_screenshotWatcher is not null)
        {
            _screenshotWatcher.EnableRaisingEvents = false;
            _screenshotWatcher.Created -= OnScreenshotFileDetected;
            _screenshotWatcher.Dispose();
        }
    }

    private void CollectActiveConsentApps(
        string keyPath,
        PrivacyChannel channel,
        HashSet<string> target,
        HashSet<string> runningProcesses,
        bool excludeSelf,
        DateTimeOffset nowUtc)
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
            if (root is null)
            {
                return;
            }

            foreach (var subName in root.GetSubKeyNames())
            {
                if (subName.Equals("NonPackaged", StringComparison.OrdinalIgnoreCase))
                {
                    using var np = root.OpenSubKey(subName, writable: false);
                    if (np is null)
                    {
                        continue;
                    }

                    foreach (var npSub in np.GetSubKeyNames())
                    {
                        CheckConsentSubKey(np, npSub, isNonPackaged: true, channel, target, runningProcesses, excludeSelf, nowUtc);
                    }
                }
                else
                {
                    CheckConsentSubKey(root, subName, isNonPackaged: false, channel, target, runningProcesses, excludeSelf, nowUtc);
                }
            }
        }
        catch
        {
        }
    }

    private void CheckConsentSubKey(
        RegistryKey parent,
        string subKeyName,
        bool isNonPackaged,
        PrivacyChannel channel,
        HashSet<string> target,
        HashSet<string> runningProcesses,
        bool excludeSelf,
        DateTimeOffset nowUtc)
    {
        try
        {
            using var sub = parent.OpenSubKey(subKeyName, writable: false);
            if (sub is null)
            {
                return;
            }

            var startRaw = sub.GetValue("LastUsedTimeStart");
            var stopRaw = sub.GetValue("LastUsedTimeStop");
            if (startRaw is null || stopRaw is null)
            {
                return;
            }

            var start = Convert.ToInt64(startRaw);
            var stop = Convert.ToInt64(stopRaw);
            if (start <= 0)
            {
                return;
            }

            var appName = isNonPackaged
                ? PrivacyStatusFormatter.ExtractNonPackagedAppName(subKeyName)
                : PrivacyStatusFormatter.ExtractPackagedAppName(subKeyName);

            if (string.IsNullOrWhiteSpace(appName) ||
                (excludeSelf &&
                 (appName.Contains("DynamicNotifier", StringComparison.OrdinalIgnoreCase) ||
                  appName.Contains("NotchIsland", StringComparison.OrdinalIgnoreCase))))
            {
                return;
            }

            if (stop == 0)
            {
                if (isNonPackaged)
                {
                    var exeBaseName = PrivacyStatusFormatter.ExtractNonPackagedExeBaseName(subKeyName);
                    // Ignore stale registry records left behind if an app exited abruptly without updating LastUsedTimeStop.
                    if (string.IsNullOrWhiteSpace(exeBaseName) || !runningProcesses.Contains(exeBaseName))
                    {
                        return;
                    }
                }

                target.Add(appName);
            }
            else if (TryFromFileTimeUtc(stop, out var stopUtc))
            {
                // Retain sub-second captures/screenshots (e.g. Snipping Tool completing between polls) for the 7s grace window.
                var age = nowUtc - stopUtc;
                if (age >= TimeSpan.FromSeconds(-2) && age <= _holdTracker.HoldDuration)
                {
                    _holdTracker.RecordActivity(channel, appName, stopUtc <= nowUtc ? stopUtc : nowUtc);
                }
            }
        }
        catch
        {
        }
    }

    private static bool TryFromFileTimeUtc(long fileTime, out DateTimeOffset timestampUtc)
    {
        try
        {
            timestampUtc = DateTimeOffset.FromFileTime(fileTime);
            return true;
        }
        catch
        {
            timestampUtc = DateTimeOffset.MinValue;
            return false;
        }
    }
}
