using System.Diagnostics;
using System.Threading.Channels;
using NotchIsland.App.Services;

namespace NotchIsland.App.Interop;

/// <summary>
/// Low-level keyboard hook for hardware volume keys so pressing volume keys updates CoreAudio
/// directly and shows NotchIsland's top flyout without triggering the native Windows volume OSD.
/// </summary>
public sealed class VolumeKeyHook : IDisposable
{
    private enum VolumeKeyAction
    {
        StepUp,
        StepDown,
        ToggleMute
    }

    private readonly CoreAudioService _audioService;
    private readonly Channel<VolumeKeyAction> _actionChannel;
    private readonly Task _workerTask;
    private Win32Native.LowLevelKeyboardProc? _proc;
    private IntPtr _hookId;
    private bool _enabled;
    private bool _disposed;

    public VolumeKeyHook(CoreAudioService audioService)
    {
        _audioService = audioService;
        _actionChannel = Channel.CreateUnbounded<VolumeKeyAction>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });
        _workerTask = Task.Run(ProcessQueueAsync);
    }

    public void SetEnabled(bool enable)
    {
        if (_disposed || _enabled == enable)
        {
            return;
        }

        _enabled = enable;
        if (enable)
        {
            InstallHook();
        }
        else
        {
            UninstallHook();
        }
    }

    private void InstallHook()
    {
        if (_hookId != IntPtr.Zero)
        {
            return;
        }

        _proc = HookCallback;
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        var modHandle = Win32Native.GetModuleHandleW(curModule?.ModuleName);
        _hookId = Win32Native.SetWindowsHookExW(Win32Native.WH_KEYBOARD_LL, _proc, modHandle, 0);
    }

    private void UninstallHook()
    {
        if (_hookId != IntPtr.Zero)
        {
            Win32Native.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
        _proc = null;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var msg = wParam.ToInt32();
            var isKeyDown = msg == Win32Native.WM_KEYDOWN || msg == Win32Native.WM_SYSKEYDOWN;
            var isKeyUp = msg == Win32Native.WM_KEYUP || msg == Win32Native.WM_SYSKEYUP;

            if (isKeyDown || isKeyUp)
            {
                var hookStruct = System.Runtime.InteropServices.Marshal.PtrToStructure<Win32Native.KBDLLHOOKSTRUCT>(lParam);
                switch ((int)hookStruct.vkCode)
                {
                    case Win32Native.VK_VOLUME_UP:
                        if (isKeyDown) _actionChannel.Writer.TryWrite(VolumeKeyAction.StepUp);
                        return (IntPtr)1;
                    case Win32Native.VK_VOLUME_DOWN:
                        if (isKeyDown) _actionChannel.Writer.TryWrite(VolumeKeyAction.StepDown);
                        return (IntPtr)1;
                    case Win32Native.VK_VOLUME_MUTE:
                        if (isKeyDown) _actionChannel.Writer.TryWrite(VolumeKeyAction.ToggleMute);
                        return (IntPtr)1;
                }
            }
        }

        return Win32Native.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private async Task ProcessQueueAsync()
    {
        await foreach (var action in _actionChannel.Reader.ReadAllAsync())
        {
            try
            {
                switch (action)
                {
                    case VolumeKeyAction.StepUp:
                        _audioService.StepSpeakerVolume(+2);
                        break;
                    case VolumeKeyAction.StepDown:
                        _audioService.StepSpeakerVolume(-2);
                        break;
                    case VolumeKeyAction.ToggleMute:
                        _audioService.ToggleSpeakerMute(triggerExternalFlyout: true);
                        break;
                }
            }
            catch
            {
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        UninstallHook();
        _actionChannel.Writer.TryComplete();
        _ = _workerTask;
    }
}
