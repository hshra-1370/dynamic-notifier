using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NotchIsland.App.Interop;
using NotchIsland.Core.Models;
using Windows.Graphics;
using Windows.System;
using Windows.UI;
using WinRT.Interop;
using WinUIEx;

namespace NotchIsland.App.Views;

public enum CaptureOverlayMode
{
    RegionSnip = 0,
    ColorPicker = 1
}

public sealed record CaptureOverlayResult(
    bool Cancelled,
    bool CaptureFullMonitor,
    int LeftPx,
    int TopPx,
    int WidthPx,
    int HeightPx,
    RgbColor? SampledColor);

public sealed partial class SnipOverlayWindow : Window
{
    private readonly CaptureOverlayMode _mode;
    private readonly TaskCompletionSource<CaptureOverlayResult> _tcs = new();
    private readonly int _screenLeftPx;
    private readonly int _screenTopPx;
    private readonly int _screenWidthPx;
    private readonly int _screenHeightPx;
    private readonly double _dpiScale;

    private bool _isDragging;
    private Windows.Foundation.Point _dragStartDip;
    private Windows.Foundation.Point _dragCurrentDip;
    private RgbColor? _lastColor;
    private bool _completed;

    public SnipOverlayWindow(CaptureOverlayMode mode, IntPtr referenceHwnd)
    {
        _mode = mode;

        var monitor = Win32Native.MonitorFromWindow(referenceHwnd, Win32Native.MONITOR_DEFAULTTONEAREST);
        var mi = new Win32Native.MONITORINFO { cbSize = Marshal.SizeOf<Win32Native.MONITORINFO>() };
        Win32Native.GetMonitorInfo(monitor, ref mi);

        _screenLeftPx = mi.rcMonitor.Left;
        _screenTopPx = mi.rcMonitor.Top;
        _screenWidthPx = Math.Max(100, mi.rcMonitor.Right - mi.rcMonitor.Left);
        _screenHeightPx = Math.Max(100, mi.rcMonitor.Bottom - mi.rcMonitor.Top);

        SystemBackdrop = new TransparentTintBackdrop();
        InitializeComponent();

        var hwnd = WindowNative.GetWindowHandle(this);
        var dpi = Win32Native.GetDpiForWindow(hwnd);
        _dpiScale = dpi > 0 ? dpi / 96.0 : 1.0;

        ConfigureOverlayWindow(hwnd);

        if (_mode == CaptureOverlayMode.ColorPicker)
        {
            OverlayRoot.Background = new SolidColorBrush(Color.FromArgb(4, 0, 0, 0));
            InstructionText.Text = "Move cursor to inspect pixel · Click to copy Hex · Esc to cancel";
            ColorSwatchBox.Visibility = Visibility.Visible;
        }
        else
        {
            OverlayRoot.Background = new SolidColorBrush(Color.FromArgb(105, 5, 7, 11));
            InstructionText.Text = "Drag to snip region · Press Enter for Full Screen · Esc to cancel";
            ColorSwatchBox.Visibility = Visibility.Collapsed;
        }

        Activated += (_, _) => FocusHost.Focus(FocusState.Programmatic);
        Closed += (_, _) => Finish(new CaptureOverlayResult(true, false, 0, 0, 0, 0, null));
    }

    public Task<CaptureOverlayResult> WaitForResultAsync() => _tcs.Task;

    private void ConfigureOverlayWindow(IntPtr hwnd)
    {
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
        }

        var style = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_STYLE).ToInt64();
        style &= ~(Win32Native.WS_CAPTION | Win32Native.WS_BORDER | Win32Native.WS_DLGFRAME | Win32Native.WS_THICKFRAME | Win32Native.WS_SYSMENU);
        style |= Win32Native.WS_POPUP;
        Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_STYLE, new IntPtr(style));

        var exStyle = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        exStyle |= Win32Native.WS_EX_TOOLWINDOW | Win32Native.WS_EX_TOPMOST;
        Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE, new IntPtr(exStyle));

        appWindow.MoveAndResize(new RectInt32(_screenLeftPx, _screenTopPx, _screenWidthPx, _screenHeightPx));
        Win32Native.SetForegroundWindow(hwnd);
    }

    private void OverlayRoot_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            Finish(new CaptureOverlayResult(true, false, 0, 0, 0, 0, null));
        }
        else if (_mode == CaptureOverlayMode.RegionSnip && e.Key is VirtualKey.Enter or VirtualKey.Space)
        {
            Finish(new CaptureOverlayResult(
                Cancelled: false,
                CaptureFullMonitor: true,
                _screenLeftPx,
                _screenTopPx,
                _screenWidthPx,
                _screenHeightPx,
                SampledColor: null));
        }
    }

    private void OverlayRoot_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(OverlayRoot);
        if (pt.Properties.IsRightButtonPressed)
        {
            Finish(new CaptureOverlayResult(true, false, 0, 0, 0, 0, null));
            return;
        }

        if (_mode == CaptureOverlayMode.ColorPicker)
        {
            var sampled = _lastColor ?? IslandWindowInterop.SampleCursorPixelColor();
            Finish(new CaptureOverlayResult(
                Cancelled: sampled is null,
                CaptureFullMonitor: false,
                0, 0, 0, 0,
                SampledColor: sampled));
            return;
        }

        _isDragging = true;
        _dragStartDip = pt.Position;
        _dragCurrentDip = pt.Position;
        OverlayRoot.CapturePointer(e.Pointer);
        UpdateSelectionVisuals();
    }

    private void OverlayRoot_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var pos = e.GetCurrentPoint(OverlayRoot).Position;

        if (_mode == CaptureOverlayMode.ColorPicker)
        {
            var sampled = IslandWindowInterop.SampleCursorPixelColor();
            if (sampled is not null)
            {
                _lastColor = sampled;
                ColorSwatchBox.Background = new SolidColorBrush(Color.FromArgb(255, sampled.Value.R, sampled.Value.G, sampled.Value.B));
                CursorBadgeText.Text = sampled.Value.ToHex();
                PositionCursorBadge(pos);
            }
            return;
        }

        if (!_isDragging)
        {
            return;
        }

        _dragCurrentDip = pos;
        UpdateSelectionVisuals();
    }

    private void OverlayRoot_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_mode != CaptureOverlayMode.RegionSnip || !_isDragging)
        {
            return;
        }

        _isDragging = false;
        OverlayRoot.ReleasePointerCaptures();

        var (leftPx, topPx, widthPx, heightPx) = ComputePixelRect();
        if (widthPx < 8 || heightPx < 8)
        {
            SelectionBox.Visibility = Visibility.Collapsed;
            CursorBadge.Visibility = Visibility.Collapsed;
            return;
        }

        Finish(new CaptureOverlayResult(
            Cancelled: false,
            CaptureFullMonitor: false,
            leftPx,
            topPx,
            widthPx,
            heightPx,
            SampledColor: null));
    }

    private void UpdateSelectionVisuals()
    {
        var left = Math.Min(_dragStartDip.X, _dragCurrentDip.X);
        var top = Math.Min(_dragStartDip.Y, _dragCurrentDip.Y);
        var width = Math.Abs(_dragCurrentDip.X - _dragStartDip.X);
        var height = Math.Abs(_dragCurrentDip.Y - _dragStartDip.Y);

        Canvas.SetLeft(SelectionBox, left);
        Canvas.SetTop(SelectionBox, top);
        SelectionBox.Width = Math.Max(1, width);
        SelectionBox.Height = Math.Max(1, height);
        SelectionBox.Visibility = Visibility.Visible;

        var (_, _, pxW, pxH) = ComputePixelRect();
        CursorBadgeText.Text = $"{pxW} × {pxH} px";
        PositionCursorBadge(new Windows.Foundation.Point(left + width, top + height));
    }

    private void PositionCursorBadge(Windows.Foundation.Point anchorDip)
    {
        var maxW = OverlayRoot.ActualWidth > 0 ? OverlayRoot.ActualWidth : _screenWidthPx / _dpiScale;
        var maxH = OverlayRoot.ActualHeight > 0 ? OverlayRoot.ActualHeight : _screenHeightPx / _dpiScale;

        var x = Math.Min(anchorDip.X + 14, Math.Max(8, maxW - 140));
        var y = Math.Min(anchorDip.Y + 14, Math.Max(8, maxH - 44));
        Canvas.SetLeft(CursorBadge, x);
        Canvas.SetTop(CursorBadge, y);
        CursorBadge.Visibility = Visibility.Visible;
    }

    private (int LeftPx, int TopPx, int WidthPx, int HeightPx) ComputePixelRect()
    {
        var leftDip = Math.Min(_dragStartDip.X, _dragCurrentDip.X);
        var topDip = Math.Min(_dragStartDip.Y, _dragCurrentDip.Y);
        var widthDip = Math.Abs(_dragCurrentDip.X - _dragStartDip.X);
        var heightDip = Math.Abs(_dragCurrentDip.Y - _dragStartDip.Y);

        var leftPx = _screenLeftPx + (int)Math.Round(leftDip * _dpiScale);
        var topPx = _screenTopPx + (int)Math.Round(topDip * _dpiScale);
        var widthPx = (int)Math.Round(widthDip * _dpiScale);
        var heightPx = (int)Math.Round(heightDip * _dpiScale);

        return (leftPx, topPx, widthPx, heightPx);
    }

    private void Finish(CaptureOverlayResult result)
    {
        if (_completed)
        {
            return;
        }
        _completed = true;

        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            Win32Native.ShowWindow(hwnd, Win32Native.SW_HIDE);
        }
        catch
        {
        }

        _tcs.TrySetResult(result);
        try
        {
            Close();
        }
        catch
        {
        }
    }
}
