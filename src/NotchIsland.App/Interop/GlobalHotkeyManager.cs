using System.Runtime.InteropServices;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;

namespace NotchIsland.App.Interop;

/// <summary>
/// Registers and dispatches global Win32 hotkeys on an existing window HWND.
/// </summary>
public sealed class GlobalHotkeyManager : IDisposable
{
    private readonly IntPtr _hwnd;
    private readonly Dictionary<int, HotkeyAction> _registeredIds = new();
    private readonly List<string> _registrationErrors = new();
    private Win32Native.WndProcDelegate? _newWndProc;
    private IntPtr _oldWndProc;
    private bool _clipboardListenerAdded;
    private bool _disposed;

    public GlobalHotkeyManager(IntPtr hwnd)
    {
        _hwnd = hwnd;
        HookWindowProc();
        _clipboardListenerAdded = Win32Native.AddClipboardFormatListener(_hwnd);
    }

    public event EventHandler<HotkeyAction>? HotkeyPressed;
    public event EventHandler? TrayLeftClicked;
    public event EventHandler? TrayRightClicked;
    public event EventHandler? DisplayMetricsChanged;
    public event EventHandler? WakeRequested;
    public event EventHandler? ClipboardUpdated;
    public event EventHandler? PowerStatusChanged;

    public static uint WakeMessageId { get; } = Win32Native.RegisterWindowMessage("NotchIsland_Wake_Msg");

    public IReadOnlyList<string> LastErrors => _registrationErrors;

    public void ApplyHotkeys(IReadOnlyDictionary<HotkeyAction, string> hotkeyMap)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        UnregisterAll();
        _registrationErrors.Clear();

        foreach (var (action, shortcutText) in hotkeyMap)
        {
            if (!HotkeyParser.TryParse(action, shortcutText, out var binding, out var parseError) || binding is null)
            {
                _registrationErrors.Add($"{action}: {parseError}");
                continue;
            }

            var id = (int)action;
            if (Win32Native.RegisterHotKey(_hwnd, id, (uint)binding.Modifiers, binding.VirtualKey))
            {
                _registeredIds[id] = action;
            }
            else
            {
                var err = Marshal.GetLastWin32Error();
                _registrationErrors.Add($"{action} ({binding.DisplayText}): in use or failed (Win32 {err})");
            }
        }
    }

    private void HookWindowProc()
    {
        _newWndProc = CustomWndProc;
        var ptr = Marshal.GetFunctionPointerForDelegate(_newWndProc);
        _oldWndProc = Win32Native.SetWindowLongPtr(_hwnd, Win32Native.GWLP_WNDPROC, ptr);
    }

    private IntPtr CustomWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == Win32Native.WM_HOTKEY)
        {
            var id = wParam.ToInt32();
            if (_registeredIds.TryGetValue(id, out var action))
            {
                HotkeyPressed?.Invoke(this, action);
                return IntPtr.Zero;
            }
        }
        else if (msg == Win32Native.WM_TRAYICON)
        {
            var eventId = (int)(lParam.ToInt64() & 0xFFFF);
            if (eventId == Win32Native.WM_LBUTTONUP || eventId == Win32Native.WM_LBUTTONDBLCLK)
            {
                TrayLeftClicked?.Invoke(this, EventArgs.Empty);
                return IntPtr.Zero;
            }
            if (eventId == Win32Native.WM_RBUTTONUP || eventId == Win32Native.WM_CONTEXTMENU)
            {
                TrayRightClicked?.Invoke(this, EventArgs.Empty);
                return IntPtr.Zero;
            }
        }
        else if (msg == Win32Native.WM_DISPLAYCHANGE || msg == Win32Native.WM_DPICHANGED)
        {
            DisplayMetricsChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (msg == Win32Native.WM_CLIPBOARDUPDATE)
        {
            ClipboardUpdated?.Invoke(this, EventArgs.Empty);
            return IntPtr.Zero;
        }
        else if (msg == Win32Native.WM_POWERBROADCAST && wParam.ToInt32() == Win32Native.PBT_APMPOWERSTATUSCHANGE)
        {
            PowerStatusChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (msg == WakeMessageId)
        {
            WakeRequested?.Invoke(this, EventArgs.Empty);
            return IntPtr.Zero;
        }

        return Win32Native.CallWindowProc(_oldWndProc, hwnd, msg, wParam, lParam);
    }

    private void UnregisterAll()
    {
        foreach (var id in _registeredIds.Keys)
        {
            Win32Native.UnregisterHotKey(_hwnd, id);
        }
        _registeredIds.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        UnregisterAll();

        if (_clipboardListenerAdded)
        {
            Win32Native.RemoveClipboardFormatListener(_hwnd);
            _clipboardListenerAdded = false;
        }

        if (_oldWndProc != IntPtr.Zero)
        {
            Win32Native.SetWindowLongPtr(_hwnd, Win32Native.GWLP_WNDPROC, _oldWndProc);
            _oldWndProc = IntPtr.Zero;
        }
        _newWndProc = null;
    }
}
