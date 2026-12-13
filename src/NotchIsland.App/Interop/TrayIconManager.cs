using System.Runtime.InteropServices;

namespace NotchIsland.App.Interop;

/// <summary>
/// Manages the Windows notification tray icon and context menu via Shell_NotifyIconW.
/// </summary>
public sealed class TrayIconManager : IDisposable
{
    private const uint TrayIconId = 1001;
    private const uint CmdToggleIsland = 1;
    private const uint CmdToggleVisibility = 2;
    private const uint CmdOpenSettings = 3;
    private const uint CmdExit = 4;

    private readonly IntPtr _hwnd;
    private IntPtr _customIconHandle;
    private bool _added;
    private bool _disposed;

    public TrayIconManager(IntPtr hwnd)
    {
        _hwnd = hwnd;
        AddIcon();
    }

    public event EventHandler? ToggleIslandRequested;
    public event EventHandler? ToggleVisibilityRequested;
    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? ExitRequested;

    private void AddIcon()
    {
        var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "notchisland.ico");
        IntPtr iconHandle = IntPtr.Zero;
        if (File.Exists(icoPath))
        {
            _customIconHandle = Win32Native.LoadImageW(
                IntPtr.Zero,
                icoPath,
                Win32Native.IMAGE_ICON,
                16,
                16,
                Win32Native.LR_LOADFROMFILE);
            iconHandle = _customIconHandle;
        }

        if (iconHandle == IntPtr.Zero)
        {
            // IDI_APPLICATION = 32512
            iconHandle = Win32Native.LoadIconW(IntPtr.Zero, new IntPtr(32512));
        }

        var nid = new Win32Native.NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<Win32Native.NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = Win32Native.NIF_MESSAGE | Win32Native.NIF_ICON | Win32Native.NIF_TIP,
            uCallbackMessage = Win32Native.WM_TRAYICON,
            hIcon = iconHandle,
            szTip = "DynamicNotifier 1.2.0 (Ctrl+Alt+N)"
        };

        _added = Win32Native.Shell_NotifyIconW(Win32Native.NIM_ADD, ref nid);
    }

    public void ShowContextMenu()
    {
        if (_disposed)
        {
            return;
        }

        var menu = Win32Native.CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            Win32Native.AppendMenuW(menu, Win32Native.MF_STRING, (UIntPtr)CmdToggleIsland, "Expand / Collapse Island  (Ctrl+Alt+N)");
            Win32Native.AppendMenuW(menu, Win32Native.MF_STRING, (UIntPtr)CmdToggleVisibility, "Show / Hide Island  (Ctrl+Alt+H)");
            Win32Native.AppendMenuW(menu, Win32Native.MF_SEPARATOR, UIntPtr.Zero, null);
            Win32Native.AppendMenuW(menu, Win32Native.MF_STRING, (UIntPtr)CmdOpenSettings, "Settings...");
            Win32Native.AppendMenuW(menu, Win32Native.MF_SEPARATOR, UIntPtr.Zero, null);
            Win32Native.AppendMenuW(menu, Win32Native.MF_STRING, (UIntPtr)CmdExit, "Exit DynamicNotifier");

            Win32Native.GetCursorPos(out var pt);
            Win32Native.SetForegroundWindow(_hwnd);

            var selected = Win32Native.TrackPopupMenuEx(
                menu,
                Win32Native.TPM_RETURNCMD | Win32Native.TPM_RIGHTBUTTON,
                pt.X,
                pt.Y,
                _hwnd,
                IntPtr.Zero);

            switch (selected)
            {
                case CmdToggleIsland:
                    ToggleIslandRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case CmdToggleVisibility:
                    ToggleVisibilityRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case CmdOpenSettings:
                    OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case CmdExit:
                    ExitRequested?.Invoke(this, EventArgs.Empty);
                    break;
            }
        }
        finally
        {
            Win32Native.DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        if (_added)
        {
            var nid = new Win32Native.NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<Win32Native.NOTIFYICONDATAW>(),
                hWnd = _hwnd,
                uID = TrayIconId
            };
            Win32Native.Shell_NotifyIconW(Win32Native.NIM_DELETE, ref nid);
            _added = false;
        }

        if (_customIconHandle != IntPtr.Zero)
        {
            Win32Native.DestroyIcon(_customIconHandle);
            _customIconHandle = IntPtr.Zero;
        }
    }
}
