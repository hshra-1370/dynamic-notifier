using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using NotchIsland.Core.Models;
using Windows.Graphics;
using WinRT.Interop;

namespace NotchIsland.App.Interop;

/// <summary>
/// Handles Win32 / AppWindow framing, topmost toolwindow flags, and monitor centering
/// without legacy 1-bit GDI window region clipping.
/// </summary>
public static class IslandWindowInterop
{
    public const int WS_EX_APPWINDOW = 0x00040000;

    public static IntPtr GetHwnd(Window window) => WindowNative.GetWindowHandle(window);

    public static AppWindow GetAppWindow(Window window)
    {
        var hwnd = GetHwnd(window);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        return AppWindow.GetFromWindowId(windowId);
    }

    public static void ConfigureOverlayWindow(Window window)
    {
        var hwnd = GetHwnd(window);
        var appWindow = GetAppWindow(window);

        try
        {
            appWindow.IsShownInSwitchers = false;
        }
        catch
        {
        }

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
        }

        // Strip standard Win32 frame/caption/border bits so DWM never draws a white outline.
        var style = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_STYLE).ToInt64();
        style &= ~(Win32Native.WS_CAPTION | Win32Native.WS_BORDER | Win32Native.WS_DLGFRAME | Win32Native.WS_THICKFRAME | Win32Native.WS_SYSMENU);
        style |= Win32Native.WS_POPUP;
        Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_STYLE, new IntPtr(style));

        var exStyle = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        exStyle = (exStyle & ~WS_EX_APPWINDOW) | Win32Native.WS_EX_TOOLWINDOW | Win32Native.WS_EX_TOPMOST;
        Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE, new IntPtr(exStyle));

        // Disable DWM non-client frame rendering, border ring, and default corner shadow.
        int ncDisabled = Win32Native.DWMNCRP_DISABLED;
        Win32Native.DwmSetWindowAttribute(hwnd, Win32Native.DWMWA_NCRENDERING_POLICY, ref ncDisabled, sizeof(int));

        uint borderNone = Win32Native.DWMWA_COLOR_NONE;
        Win32Native.DwmSetWindowAttribute(hwnd, Win32Native.DWMWA_BORDER_COLOR, ref borderNone, sizeof(uint));

        int cornerDoNotRound = Win32Native.DWMWCP_DONOTROUND;
        Win32Native.DwmSetWindowAttribute(hwnd, Win32Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerDoNotRound, sizeof(int));

        int darkMode = 1;
        Win32Native.DwmSetWindowAttribute(hwnd, Win32Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

        // Clear any legacy region and commit style changes.
        Win32Native.SetWindowRgn(hwnd, IntPtr.Zero, true);
        Win32Native.SetWindowPos(
            hwnd,
            Win32Native.HWND_TOPMOST,
            0, 0, 0, 0,
            Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOACTIVATE | Win32Native.SWP_NOOWNERZORDER | Win32Native.SWP_FRAMECHANGED);
    }

    public static bool HasTopmostStyle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var exStyle = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        return (exStyle & Win32Native.WS_EX_TOPMOST) != 0;
    }

    public static void EnsureTopmost(Window window)
    {
        var hwnd = GetHwnd(window);
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var appWindow = GetAppWindow(window);
        if (appWindow.Presenter is OverlappedPresenter presenter && !presenter.IsAlwaysOnTop)
        {
            presenter.IsAlwaysOnTop = true;
        }

        var exStyle = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        var desiredExStyle = (exStyle & ~WS_EX_APPWINDOW) | Win32Native.WS_EX_TOOLWINDOW | Win32Native.WS_EX_TOPMOST;
        var flags = Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOACTIVATE | Win32Native.SWP_NOOWNERZORDER;

        if (desiredExStyle != exStyle)
        {
            Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE, new IntPtr(desiredExStyle));
            flags |= Win32Native.SWP_FRAMECHANGED;
        }

        Win32Native.SetWindowPos(
            hwnd,
            Win32Native.HWND_TOPMOST,
            0, 0, 0, 0,
            flags);
    }

    public static (int PxWidth, int PxHeight, float RadiusPx) PositionTopCenter(
        Window window,
        double dipWidth,
        double dipHeight,
        IslandShape shape,
        double cornerRadiusDip,
        double? topOffsetDipOverride = null)
    {
        var hwnd = GetHwnd(window);
        var appWindow = GetAppWindow(window);

        var dpi = Win32Native.GetDpiForWindow(hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;

        var monitor = Win32Native.MonitorFromWindow(hwnd, Win32Native.MONITOR_DEFAULTTONEAREST);
        var mi = new Win32Native.MONITORINFO { cbSize = Marshal.SizeOf<Win32Native.MONITORINFO>() };
        Win32Native.GetMonitorInfo(monitor, ref mi);

        var topOffsetDip = topOffsetDipOverride ?? (shape == IslandShape.Island ? 10.0 : 0.0);
        var pxWidth = Math.Max(1, (int)Math.Round(dipWidth * scale));
        var pxHeight = Math.Max(1, (int)Math.Round(dipHeight * scale));
        var pxTopOffset = (int)Math.Round(topOffsetDip * scale);

        var monitorWidth = mi.rcMonitor.Right - mi.rcMonitor.Left;
        var pxX = mi.rcMonitor.Left + ((monitorWidth - pxWidth) / 2);
        var pxY = mi.rcMonitor.Top + pxTopOffset;

        var pos = appWindow.Position;
        var sz = appWindow.Size;
        if (pos.X != pxX || pos.Y != pxY || sz.Width != pxWidth || sz.Height != pxHeight)
        {
            appWindow.MoveAndResize(new RectInt32(pxX, pxY, pxWidth, pxHeight));
        }

        return (pxWidth, pxHeight, (float)(cornerRadiusDip * scale));
    }

    public static RgbColor? SampleCursorPixelColor()
    {
        if (!Win32Native.GetCursorPos(out var pt))
        {
            return null;
        }

        var hdc = Win32Native.GetDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var pixel = Win32Native.GetPixel(hdc, pt.X, pt.Y);
            if (pixel == 0xFFFFFFFF)
            {
                return null;
            }

            var r = (byte)(pixel & 0xFF);
            var g = (byte)((pixel >> 8) & 0xFF);
            var b = (byte)((pixel >> 16) & 0xFF);
            return new RgbColor(r, g, b);
        }
        finally
        {
            Win32Native.ReleaseDC(IntPtr.Zero, hdc);
        }
    }
}
