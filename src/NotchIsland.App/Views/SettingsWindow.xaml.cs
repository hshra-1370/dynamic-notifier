using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.Web.WebView2.Core;
using NotchIsland.App.Interop;
using NotchIsland.App.Services;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;
using Windows.Graphics;
using Windows.Storage.Streams;
using Windows.UI;
using WinRT.Interop;

namespace NotchIsland.App.Views;

public sealed partial class SettingsWindow : Window
{
    private const double FixedWindowWidthDip = 920.0;
    private const double TargetWindowHeightDip = 700.0;
    private const string VirtualHostName = "settings.dynamicnotifier.local";

    private static readonly JsonSerializerOptions BridgeJsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly SettingsService _settingsService;
    private readonly GlobalHotkeyManager? _hotkeyManager;
    private readonly ClipboardHistoryStore? _clipboardStore;
    private readonly List<string> _fontFamilies = new();
    private readonly TaskCompletionSource<bool> _navigationReadyTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private bool _isApplyingWindowSize;
    private bool _isApplyingFromWebView;
    private bool _webViewInitialized;
    private bool _closed;

    public SettingsWindow(
        SettingsService settingsService,
        GlobalHotkeyManager? hotkeyManager,
        ClipboardHistoryStore? clipboardStore = null)
    {
        _settingsService = settingsService;
        _hotkeyManager = hotkeyManager;
        _clipboardStore = clipboardStore;

        InitializeComponent();
        ConfigureWindowChrome();

        _fontFamilies.AddRange(SystemFontProvider.GetInstalledFontFamilies());
        _settingsService.SettingsChanged += OnExternalSettingsChanged;
        Closed += (_, _) =>
        {
            _closed = true;
            _settingsService.SettingsChanged -= OnExternalSettingsChanged;
            _navigationReadyTcs.TrySetResult(false);
        };

        _ = InitializeWebViewAsync();
    }

    internal FrameworkElement GetPreviewElement() => SettingsRootLayout;

    internal async Task<bool> CaptureWebPreviewAsync(string outputPngPath)
    {
        try
        {
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            await _navigationReadyTcs.Task.WaitAsync(timeoutCts.Token);
            if (_closed || SettingsWebView.CoreWebView2 is null)
            {
                return false;
            }

            await Task.Delay(500, timeoutCts.Token);
            if (_closed || SettingsWebView.CoreWebView2 is null)
            {
                return false;
            }

            using var stream = new InMemoryRandomAccessStream();
            await SettingsWebView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
            stream.Seek(0);

            var dir = Path.GetDirectoryName(outputPngPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            using var readStream = stream.AsStreamForRead();
            using var fs = File.Create(outputPngPath);
            await readStream.CopyToAsync(fs, timeoutCts.Token);
            return File.Exists(outputPngPath) && new FileInfo(outputPngPath).Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private void OnExternalSettingsChanged(object? sender, IslandSettings updated)
    {
        if (_isApplyingFromWebView || _closed)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() => PushStateToWebView(updated));
    }

    private void ConfigureWindowChrome()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);

        var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "notchisland.ico");
        if (File.Exists(icoPath))
        {
            appWindow.SetIcon(icoPath);
        }

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(true, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
        }

        EnforceFixedWindowSize();
        appWindow.Changed += (_, args) =>
        {
            if (args.DidSizeChange)
            {
                DispatcherQueue.TryEnqueue(EnforceFixedWindowSize);
            }
        };

        TitleBarDragRegion.SizeChanged += (_, _) => UpdateCaptionDragRegion();
        UpdateCaptionDragRegion();

        int dark = 1;
        Win32Native.DwmSetWindowAttribute(hwnd, Win32Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
    }

    private void EnforceFixedWindowSize()
    {
        if (_isApplyingWindowSize || _closed)
        {
            return;
        }

        _isApplyingWindowSize = true;
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = AppWindow.GetFromWindowId(windowId);

            var dpi = Win32Native.GetDpiForWindow(hwnd);
            var dpiScale = dpi > 0 ? dpi / 96.0 : 1.0;

            var targetW = (int)Math.Round(FixedWindowWidthDip * dpiScale);
            var targetH = (int)Math.Round(TargetWindowHeightDip * dpiScale);

            var hMon = Win32Native.MonitorFromWindow(hwnd, Win32Native.MONITOR_DEFAULTTONEAREST);
            var mi = new Win32Native.MONITORINFO { cbSize = Marshal.SizeOf<Win32Native.MONITORINFO>() };
            if (hMon != IntPtr.Zero && Win32Native.GetMonitorInfo(hMon, ref mi))
            {
                var workW = mi.rcWork.Right - mi.rcWork.Left;
                var workH = mi.rcWork.Bottom - mi.rcWork.Top;
                targetW = Math.Min(targetW, Math.Max(680, workW - 24));
                targetH = Math.Min(targetH, Math.Max(520, workH - 48));
            }

            var current = appWindow.Size;
            if (current.Width != targetW || current.Height != targetH)
            {
                appWindow.Resize(new SizeInt32(targetW, targetH));
            }
        }
        finally
        {
            _isApplyingWindowSize = false;
        }
    }

    private void UpdateCaptionDragRegion()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var dpi = Math.Max(96.0, Win32Native.GetDpiForWindow(hwnd));
            var scale = dpi / 96.0;
            var w = Math.Max(1, (int)Math.Round(TitleBarDragRegion.ActualWidth * scale));
            var h = Math.Max(1, (int)Math.Round(TitleBarDragRegion.ActualHeight * scale));
            var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
            var nonClient = InputNonClientPointerSource.GetForWindowId(windowId);
            nonClient.SetRegionRects(NonClientRegionKind.Caption, new[] { new RectInt32(0, 0, w, h) });
        }
        catch
        {
        }
    }

    private void SettingsCloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private async Task InitializeWebViewAsync()
    {
        try
        {
            SettingsWebView.DefaultBackgroundColor = Color.FromArgb(255, 15, 30, 54);

            var userDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DynamicNotifier",
                "WebView2Data");
            Directory.CreateDirectory(userDataDir);

            var env = await CoreWebView2Environment.CreateWithOptionsAsync(
                browserExecutableFolder: null,
                userDataFolder: userDataDir,
                options: new CoreWebView2EnvironmentOptions());
            await SettingsWebView.EnsureCoreWebView2Async(env);
            if (_closed || SettingsWebView.CoreWebView2 is null)
            {
                _navigationReadyTcs.TrySetResult(false);
                return;
            }

            var core = SettingsWebView.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;

            var webRoot = Path.Combine(AppContext.BaseDirectory, "Assets", "SettingsWeb");
            if (Directory.Exists(webRoot))
            {
                core.SetVirtualHostNameToFolderMapping(
                    VirtualHostName,
                    webRoot,
                    CoreWebView2HostResourceAccessKind.Allow);
            }

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationCompleted += (_, args) =>
            {
                if (args.IsSuccess)
                {
                    _webViewInitialized = true;
                    PushStateToWebView(_settingsService.Current);
                    _navigationReadyTcs.TrySetResult(true);
                }
                else
                {
                    _navigationReadyTcs.TrySetResult(false);
                }
            };

            SettingsWebView.Source = new Uri($"https://{VirtualHostName}/index.html");
        }
        catch
        {
            _navigationReadyTcs.TrySetResult(false);
        }
    }

    private void PushStateToWebView(IslandSettings settings)
    {
        if (_closed || !_webViewInitialized || SettingsWebView.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            var payload = new
            {
                type = "state",
                settings,
                fontFamilies = _fontFamilies,
                startWithWindows = StartupService.IsEnabled(),
                settingsPath = _settingsService.SettingsPath,
                clipboardPath = _clipboardStore?.StorePath ?? string.Empty,
                hotkeyErrors = _hotkeyManager?.LastErrors ?? (IReadOnlyList<string>)Array.Empty<string>()
            };

            var json = JsonSerializer.Serialize(payload, BridgeJsonOptions);
            SettingsWebView.CoreWebView2.PostWebMessageAsJson(json);
        }
        catch
        {
        }
    }

    private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            using var doc = JsonDocument.Parse(args.WebMessageAsJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeProp))
            {
                return;
            }

            switch (typeProp.GetString())
            {
                case "ready":
                    PushStateToWebView(_settingsService.Current);
                    break;

                case "updateSettings":
                    if (root.TryGetProperty("patch", out var patchElem) && patchElem.ValueKind == JsonValueKind.Object)
                    {
                        ApplySettingsPatch(patchElem);
                    }
                    break;

                case "setStartWithWindows":
                    if (root.TryGetProperty("enabled", out var enabledElem))
                    {
                        StartupService.SetEnabled(enabledElem.GetBoolean());
                        PushStateToWebView(_settingsService.Current);
                    }
                    break;

                case "browseVideoWallpaper":
                    var chosen = PickVideoFileWithWin32Dialog();
                    if (!string.IsNullOrWhiteSpace(chosen))
                    {
                        _settingsService.Update(s =>
                        {
                            s.VideoWallpaperPath = chosen;
                            s.EnableVideoWallpaper = true;
                        });
                        PushStateToWebView(_settingsService.Current);
                    }
                    break;

                case "clearVideoWallpaper":
                    _settingsService.Update(s =>
                    {
                        s.VideoWallpaperPath = string.Empty;
                        s.EnableVideoWallpaper = false;
                    });
                    PushStateToWebView(_settingsService.Current);
                    break;

                case "updateHotkey":
                    if (root.TryGetProperty("action", out var actElem) &&
                        root.TryGetProperty("shortcut", out var keyElem) &&
                        Enum.TryParse<HotkeyAction>(actElem.GetString(), out var action))
                    {
                        var candidate = keyElem.GetString() ?? string.Empty;
                        if (HotkeyParser.TryParse(action, candidate, out var binding, out _) && binding is not null)
                        {
                            _settingsService.Update(s => s.Hotkeys[action] = binding.DisplayText);
                        }
                        PushStateToWebView(_settingsService.Current);
                    }
                    break;

                case "resetHotkey":
                    if (root.TryGetProperty("action", out var resetActElem) &&
                        Enum.TryParse<HotkeyAction>(resetActElem.GetString(), out var resetAction))
                    {
                        var defaults = HotkeyDefaults.CreateDefaultMap();
                        if (defaults.TryGetValue(resetAction, out var defKey))
                        {
                            _settingsService.Update(s => s.Hotkeys[resetAction] = defKey);
                            PushStateToWebView(_settingsService.Current);
                        }
                    }
                    break;

                case "resetAllHotkeys":
                    _settingsService.Update(s => s.Hotkeys = HotkeyDefaults.CreateDefaultMap());
                    PushStateToWebView(_settingsService.Current);
                    break;

                case "openWindowsNotificationSettings":
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:notifications")
                        {
                            UseShellExecute = true
                        });
                    }
                    catch
                    {
                    }
                    break;
            }
        }
        catch
        {
        }
    }

    private void ApplySettingsPatch(JsonElement patch)
    {
        _isApplyingFromWebView = true;
        try
        {
            _settingsService.Update(s =>
            {
                foreach (var prop in patch.EnumerateObject())
                {
                    switch (prop.Name)
                    {
                        case nameof(IslandSettings.Shape):
                            if (Enum.TryParse<IslandShape>(prop.Value.GetString(), out var shape))
                                s.Shape = shape;
                            break;
                        case nameof(IslandSettings.IslandTopOffsetDip):
                            s.IslandTopOffsetDip = prop.Value.GetDouble();
                            break;
                        case nameof(IslandSettings.Theme):
                            if (Enum.TryParse<IslandTheme>(prop.Value.GetString(), out var theme))
                                s.Theme = theme;
                            break;
                        case nameof(IslandSettings.GlassOpacityPercent):
                            s.GlassOpacityPercent = prop.Value.GetDouble();
                            break;
                        case nameof(IslandSettings.GlassBlurPercent):
                            s.GlassBlurPercent = prop.Value.GetDouble();
                            break;
                        case nameof(IslandSettings.FontFamily):
                            s.FontFamily = prop.Value.GetString() ?? IslandSettings.DefaultFontFamily;
                            break;
                        case nameof(IslandSettings.FontSize):
                            s.FontSize = prop.Value.GetDouble();
                            break;
                        case nameof(IslandSettings.ScalePercent):
                            s.ScalePercent = prop.Value.GetDouble();
                            break;
                        case nameof(IslandSettings.ExpandOnHover):
                            s.ExpandOnHover = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.HoverOpenDelayMs):
                            s.HoverOpenDelayMs = prop.Value.GetInt32();
                            break;
                        case nameof(IslandSettings.AnimationSpeedMultiplier):
                            s.AnimationSpeedMultiplier = prop.Value.GetDouble();
                            break;
                        case nameof(IslandSettings.ShowOnlyOnDesktop):
                            s.ShowOnlyOnDesktop = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.TopEdgeRevealSeconds):
                            s.TopEdgeRevealSeconds = prop.Value.GetInt32();
                            break;
                        case nameof(IslandSettings.ShowLyricsByDefault):
                            s.ShowLyricsByDefault = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.SaveClipboardHistory):
                            s.SaveClipboardHistory = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.ShowSystemFlyouts):
                            s.ShowSystemFlyouts = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.SuppressNativeVolumeFlyout):
                            s.SuppressNativeVolumeFlyout = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.ShowSystemNotifications):
                            s.ShowSystemNotifications = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.SuppressDefaultNotificationBanners):
                            s.SuppressDefaultNotificationBanners = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.RedirectExternalNotificationPopups):
                            s.RedirectExternalNotificationPopups = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.ShowPrivacyDots):
                            s.ShowPrivacyDots = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.ShowQuickControlsBrightness):
                            s.ShowQuickControlsBrightness = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.ShowQuickControlsPowerModes):
                            s.ShowQuickControlsPowerModes = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.MonitorAiAgents):
                            s.MonitorAiAgents = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.EnableLocalServer):
                            s.EnableLocalServer = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.LocalServerPort):
                            s.LocalServerPort = prop.Value.GetInt32();
                            break;
                        case nameof(IslandSettings.EnableVideoWallpaper):
                            s.EnableVideoWallpaper = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.MuteVideoWallpaper):
                            s.MuteVideoWallpaper = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.WallpaperGrayscale):
                            s.WallpaperGrayscale = prop.Value.GetBoolean();
                            break;
                        case nameof(IslandSettings.WallpaperHueDegrees):
                            s.WallpaperHueDegrees = prop.Value.GetDouble();
                            break;
                        case nameof(IslandSettings.WallpaperSaturationPercent):
                            s.WallpaperSaturationPercent = prop.Value.GetDouble();
                            break;
                        case nameof(IslandSettings.WallpaperBrightnessPercent):
                            s.WallpaperBrightnessPercent = prop.Value.GetDouble();
                            break;
                        case nameof(IslandSettings.WallpaperContrastPercent):
                            s.WallpaperContrastPercent = prop.Value.GetDouble();
                            break;
                        case nameof(IslandSettings.WallpaperRedPercent):
                            s.WallpaperRedPercent = prop.Value.GetDouble();
                            break;
                        case nameof(IslandSettings.WallpaperGreenPercent):
                            s.WallpaperGreenPercent = prop.Value.GetDouble();
                            break;
                        case nameof(IslandSettings.WallpaperBluePercent):
                            s.WallpaperBluePercent = prop.Value.GetDouble();
                            break;
                    }
                }
            });
        }
        finally
        {
            _isApplyingFromWebView = false;
        }
    }

    private string? PickVideoFileWithWin32Dialog()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        const int maxChars = 1024;
        var bufferPtr = Marshal.AllocHGlobal(maxChars * 2);
        try
        {
            for (var i = 0; i < maxChars * 2; i++)
            {
                Marshal.WriteByte(bufferPtr, i, 0);
            }

            const string filter =
                "Video Files (*.mp4;*.mkv;*.mov;*.webm;*.wmv;*.avi;*.m4v)\0*.mp4;*.mkv;*.mov;*.webm;*.wmv;*.avi;*.m4v\0All Files (*.*)\0*.*\0\0";
            var ofn = new Win32Native.OPENFILENAMEW
            {
                lStructSize = Marshal.SizeOf<Win32Native.OPENFILENAMEW>(),
                hwndOwner = hwnd,
                lpstrFilter = filter,
                nFilterIndex = 1,
                lpstrFile = bufferPtr,
                nMaxFile = maxChars,
                lpstrTitle = "Select Local Video Wallpaper (HDR / 10-bit / 4K)",
                Flags = Win32Native.OFN_FILEMUSTEXIST | Win32Native.OFN_PATHMUSTEXIST | Win32Native.OFN_NOCHANGEDIR
            };

            return Win32Native.GetOpenFileNameW(ref ofn)
                ? Marshal.PtrToStringUni(bufferPtr)
                : null;
        }
        finally
        {
            Marshal.FreeHGlobal(bufferPtr);
        }
    }
}
