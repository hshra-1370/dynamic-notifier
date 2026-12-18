using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using NotchIsland.App.Interop;
using NotchIsland.App.Services;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using Windows.UI;

namespace NotchIsland.App.Views;

public enum IslandTab
{
    Media = 0,
    Clipboard = 1,
    Controls = 2,
    Calls = 3,
    Notifications = 4,
    Tools = 5
}

public sealed partial class IslandWindow : Window
{
    private const double CollapsedIdleWidthDip = 114;
    private const double CollapsedIdlePrivacyWidthDip = 142;
    private const double CollapsedIdleHeightDip = 34;
    private const double CollapsedMediaWidthDip = 252;
    private const double CollapsedFlyoutWidthDip = 272;
    private const double CollapsedFlyoutHeightDip = 42;
    private const double CollapsedNotificationWidthDip = 368;
    private const double CollapsedNotificationHeightDip = 52;
    private const double CollapsedToastWidthDip = 296;
    private const double CollapsedHeightDip = 36;

    private const double ExpandedWidthDip = 436;
    private const double ExpandedMediaHeightDip = 204;
    private const double ExpandedLyricsHeightDip = 442;
    private const double ExpandedClipboardHeightDip = 250;
    private const double ExpandedControlsHeightDip = 250;
    private const double ExpandedControlsNoPowerHeightDip = 228;
    private const double QuickCapsuleDefaultHeightDip = 138.0;
    private const double QuickCapsuleExpandedHeightDip = 160.0;
    private const double QuickCapsulePairWidthDip = 62.0;
    private const double QuickCapsuleSoloVolumeWidthDip = 74.0;
    private const double ExpandedCallsHeightDip = 238;
    private const double ExpandedCallsCameraHeightDip = 414;
    private const double ExpandedNotificationsHeightDip = 368;
    private const double ExpandedToolsHeightDip = 382;

    private readonly SettingsService _settingsService;
    private readonly SmtcMediaService _mediaService;
    private readonly LrclibClient _lrclibClient;
    private readonly ClipboardHistoryStore _clipboardStore;
    private readonly CoreAudioService _coreAudioService;
    private readonly BrightnessService _brightnessService;
    private readonly BatteryMonitorService _batteryService;
    private readonly PrivacyMonitorService _privacyService;
    private readonly ClipboardMonitorService _clipboardMonitor;
    private readonly CameraMirrorService _cameraMirror;
    private readonly VolumeKeyHook _volumeKeyHook;
    private readonly WindowsNotificationService _notificationService;
    private readonly ExternalOverlayNotificationService _externalNotificationService;
    private readonly SystemOverlaySuppressor _overlaySuppressor = new();
    private readonly StatusBoardService _statusBoard = new();
    private readonly LocalStatusHttpServer _localServer;
    private readonly AiAgentMonitorService _agentMonitor;
    private readonly ScreenCaptureService _screenCapture = new();
    private readonly ScreenRecorderService _screenRecorder = new();
    private readonly QuickControlsService _quickControls = new();
    private readonly IslandVisibilityController _visibilityController = new();
    private readonly bool _enableSystemIntegration;
    private readonly DispatcherQueue _dispatcher;

    private readonly AlwaysActiveAcrylicBackdrop _acrylicBackdrop = new();
    private readonly LiquidGlassLensRenderer _glassLensRenderer = new();
    private double _lastDpiScale = 1.0;
    private IslandSettings? _lastAppliedSettings;
    private string? _lastTypographyFontFamily;
    private double _lastTypographyFontSize = double.NaN;

    private GlobalHotkeyManager? _hotkeyManager;
    private TrayIconManager? _trayManager;
    private SettingsWindow? _settingsWindow;
    private WallpaperWindow? _wallpaperWindow;

    private DispatcherQueueTimer? _hoverOpenTimer;
    private DispatcherQueueTimer? _hoverCloseTimer;
    private DispatcherQueueTimer? _tickTimer;
    private DispatcherQueueTimer? _toastTimer;
    private DispatcherQueueTimer? _flyoutTimer;
    private DispatcherQueueTimer? _notificationTimer;
    private DispatcherQueueTimer? _privacyPollTimer;
    private DispatcherQueueTimer? _visibilityPollTimer;
    private DispatcherQueueTimer? _toastSuppressSweepTimer;
    private int _toastSuppressSweepsRemaining;

    private CancellationTokenSource? _lyricsCts;
    private MediaTrackInfo _currentTrack = new();
    private LyricsResult _currentLyrics = LyricsResult.Empty(string.Empty);
    private PrivacyStatusInfo _privacyStatus = PrivacyStatusInfo.Idle;
    private SystemNotificationItem? _activeNotification;
    private readonly List<SystemNotificationItem> _previewNotifications = new();
    private readonly List<BuildOrAgentStatusItem> _previewStatusItems = new();
    private bool _hasUnreadNotifications;
    private bool _hasSystemBattery;
    private BatteryStatusInfo _lastBattery = BatteryStatusInfo.Unavailable;
    private int _currentSpeakerPct = 50;
    private bool _currentSpeakerMuted;
    private int _currentBrightnessPct = 100;
    private bool _brightnessSupported = true;
    private double _quickCapsuleHeightDip = QuickCapsuleDefaultHeightDip;
    private bool _isDraggingBrightnessCapsule;
    private bool _isDraggingVolumeCapsule;
    private TimeSpan _recordingElapsed;
    private string _loadedLyricsKey = string.Empty;
    private int _activeLyricIndex = -1;
    private readonly List<LyricButtonEntry> _lyricEntries = new();

    private IslandTab _activeTab = IslandTab.Media;
    private ClipboardFilterTab _clipboardFilter = ClipboardFilterTab.All;

    private bool _isExpanded;
    private bool _isPinnedOpen;
    private bool _isLyricsOpen;
    private bool _isCameraMirrorOpen;
    private bool _isHidden;
    private bool _isManuallyHidden;
    private bool _isPointerInside;
    private bool _isToastVisible;
    private FlyoutKind? _activeFlyoutKind;
    private const int WaveformBarCount = 74;
    private bool _isUserScrubbing;
    private bool _isUpdatingControlsUi;
    private bool _isDraggingMediaVolume;
    private double _scrubFraction;
    private readonly List<Border> _waveformBars = new(WaveformBarCount);
    private readonly List<ScaleTransform> _waveformScales = new(WaveformBarCount);
    private double[] _waveformWeights = new double[WaveformBarCount];
    private string _waveformSeedKey = string.Empty;
    private double _lastWaveformLayoutWidth = -1;
    private SolidColorBrush _waveformPlayedBrush = new(Color.FromArgb(255, 240, 110, 120));
    private readonly SolidColorBrush _waveformTrailingBrush = new(Color.FromArgb(132, 255, 255, 255));
    private readonly SolidColorBrush _waveformUnplayedBrush = new(Color.FromArgb(72, 255, 255, 255));
    private readonly SolidColorBrush _waveformIdleBrush = new(Color.FromArgb(44, 255, 255, 255));

    private string _appliedMediaVisualKey = string.Empty;
    private byte[]? _appliedThumbnailBytes;
    private AlbumPalette? _appliedPalette;
    private bool _wasMediaActiveForTrack;
    private string _lastClockText = string.Empty;
    private string _lastElapsedText = string.Empty;
    private string _lastRemainingText = string.Empty;

    private DateTimeOffset _manualLyricsScrollUntil = DateTimeOffset.MinValue;
    private bool _didReapplyAfterActivate;

    // Smooth resize, crossfade & top-edge slide state
    private double _animWidth = CollapsedIdleWidthDip;
    private double _animHeight = CollapsedIdleHeightDip;
    private double _animRadius = 17;
    private double _animEarDip;
    private double _animTopOffsetDip = 10;
    private double _targetWidth = CollapsedIdleWidthDip;
    private double _targetHeight = CollapsedIdleHeightDip;
    private double _targetRadius = 17;
    private double _targetEarDip;
    private double _targetTopOffsetDip = 10;
    private double _hostWidthDip = CollapsedIdleWidthDip;
    private double _hostHeightDip = CollapsedIdleHeightDip;
    private double _collapsedStageWidth = CollapsedIdleWidthDip;
    private double _collapsedStageHeight = CollapsedIdleHeightDip;
    private double _collapsedContentWidthDip = CollapsedIdleWidthDip;
    private double _collapsedContentHeightDip = CollapsedIdleHeightDip;
    private double _expandedStageWidth = ExpandedWidthDip;
    private double _expandedStageHeight = ExpandedMediaHeightDip;
    private double _expandedContentWidthDip = ExpandedWidthDip;
    private double _expandedContentHeightDip = ExpandedMediaHeightDip;
    private double _quickTileGridMinHeightDip = QuickCapsuleDefaultHeightDip;
    private bool _isSlidingOut;
    private long _lastRenderTimestamp = Stopwatch.GetTimestamp();
    private bool _isGeometryAnimating;
    private bool _isRenderLoopAttached;
    private double _playbackAnimSeconds;
    private Microsoft.UI.Composition.CompositionGeometricClip? _shellClip;
    private Microsoft.UI.Composition.CompositionRoundedRectangleGeometry? _shellClipGeom;
    private Microsoft.UI.Composition.CompositionPathGeometry? _shellPathClipGeom;
    private Microsoft.Graphics.Canvas.CanvasDevice? _shellClipDevice;
    private Microsoft.Graphics.Canvas.Geometry.CanvasGeometry? _activeShellClipGeom;
    private Microsoft.Graphics.Canvas.Geometry.CanvasGeometry? _retiredShellClipGeom;
    private float _lastClipWidth = -1f;
    private float _lastClipHeight = -1f;
    private float _lastClipRadius = -1f;
    private float _lastClipEarDip = -1f;
    private bool _lastClipIsNotch;
    private readonly NotchShapeGeometry.XamlNotchPathHolder _notchFillPath = new(isClosed: true);
    private readonly NotchShapeGeometry.XamlNotchPathHolder _notchStrokePath = new(isClosed: false);
    private bool _lastRgnIsFull = true;
    private Win32Native.RECT _lastRgnRect;
    private IntPtr _lastObscuringHwnd;
    private DateTimeOffset _lastTopmostPromoteAt = DateTimeOffset.MinValue;

    private int _batteryPollCounter;
    private int _privacyPollInFlight;

    private readonly Dictionary<Guid, ClipboardCardSlot> _clipboardCardCache = new();
    private readonly Dictionary<string, BitmapImage> _clipboardThumbnailCache = new(StringComparer.Ordinal);
    private readonly Queue<string> _clipboardThumbnailLru = new();
    private readonly HashSet<Guid> _desiredClipboardIds = new();
    private long _renderedClipboardVersion = -1;
    private ClipboardFilterTab _renderedClipboardFilter = (ClipboardFilterTab)(-1);
    private bool _isClipboardUiDirty = true;
    private double _cachedClipboardHeaderWidthDip = double.NaN;

    private string? _lastMediaTooltip;
    private string? _lastClipboardTooltip;
    private string? _lastCallsTooltip;
    private string? _lastNotifTooltip;
    private string? _lastToolsTooltip;
    private string? _lastMicBadgeTooltip;
    private string? _lastCamBadgeTooltip;
    private string? _lastScreenBadgeTooltip;

    private static readonly DependencyProperty BaselineFontSizeProperty =
        DependencyProperty.RegisterAttached(
            "BaselineFontSize",
            typeof(double),
            typeof(IslandWindow),
            new PropertyMetadata(0.0));

    private FontFamily _currentFontFamily = SystemFontProvider.CreateFontFamily(IslandSettings.DefaultFontFamily);
    private double _currentFontScale = 1.0;
    private double _measuredIdleTextWidth;
    private double _measuredIdleTextHeight;
    private double _measuredIdlePrivacyWidth;
    private double _measuredMediaPrivacyWidth;

    private static double GetOrCaptureBaselineFontSize(DependencyObject obj, double currentFontSize)
    {
        var stored = (double)obj.GetValue(BaselineFontSizeProperty);
        if (stored > 0.0)
        {
            return stored;
        }

        var safe = currentFontSize > 0.0 ? currentFontSize : IslandSettings.DefaultFontSize;
        obj.SetValue(BaselineFontSizeProperty, safe);
        return safe;
    }

    private bool IsMediaActive =>
        _currentTrack.HasTrack &&
        _currentTrack.PlaybackState is MediaPlaybackState.Playing or MediaPlaybackState.Paused or MediaPlaybackState.Opened or MediaPlaybackState.Changing;

    public IslandWindow(
        SettingsService settingsService,
        SmtcMediaService mediaService,
        LrclibClient lrclibClient,
        ClipboardHistoryStore clipboardStore,
        CoreAudioService coreAudioService,
        BrightnessService brightnessService,
        BatteryMonitorService batteryService,
        PrivacyMonitorService privacyService,
        WindowsNotificationService? notificationService = null,
        bool enableSystemIntegration = true)
    {
        _settingsService = settingsService;
        _mediaService = mediaService;
        _lrclibClient = lrclibClient;
        _clipboardStore = clipboardStore;
        _coreAudioService = coreAudioService;
        _brightnessService = brightnessService;
        _batteryService = batteryService;
        _privacyService = privacyService;
        _notificationService = notificationService ?? new WindowsNotificationService();
        _externalNotificationService = new ExternalOverlayNotificationService(_notificationService);
        _localServer = new LocalStatusHttpServer(_statusBoard);
        _agentMonitor = new AiAgentMonitorService(_statusBoard);
        _enableSystemIntegration = enableSystemIntegration;
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        _clipboardMonitor = new ClipboardMonitorService(_clipboardStore, _settingsService);
        _cameraMirror = new CameraMirrorService(_dispatcher);
        _volumeKeyHook = new VolumeKeyHook(_coreAudioService);

        InitializeComponent();
        NotchSurfacePath.Data = _notchFillPath.Geometry;
        NotchStrokePath.Data = _notchStrokePath.Geometry;
        InitializeWaveformBars();

        var initial = _settingsService.Current;
        _animTopOffsetDip = _targetTopOffsetDip = GetNormalTopOffsetDip(initial);
        _isLyricsOpen = initial.ShowLyricsByDefault;
        LyricsDrawer.Visibility = _isLyricsOpen ? Visibility.Visible : Visibility.Collapsed;
        CameraMirrorImage.Source = _cameraMirror.ImageSource;

        ConfigureWindowAndManagers();
        ApplyVisualSettings(initial);
        _lastAppliedSettings = initial.Clone();
        StartTimers();

        _settingsService.SettingsChanged += OnSettingsChanged;
        _mediaService.TrackChanged += OnMediaTrackChanged;
        _clipboardStore.Changed += OnClipboardStoreChanged;
        _coreAudioService.SpeakerVolumeChanged += OnSpeakerVolumeChanged;
        _coreAudioService.MicMuteChanged += OnMicMuteChanged;
        _brightnessService.ExternalBrightnessChanged += OnExternalBrightnessChanged;
        _batteryService.StatusChanged += OnBatteryStatusChanged;
        _privacyService.PrivacyChanged += OnPrivacyStatusChanged;
        _notificationService.NotificationReceived += OnNotificationReceived;
        _notificationService.HistoryChanged += OnNotificationsHistoryChanged;
        _notificationService.DatabaseActivityDetected += OnNotificationDatabaseActivity;
        _overlaySuppressor.ToastBannerSuppressed += (_, _) => _notificationService.TriggerImmediateCheck();
        _overlaySuppressor.ExternalNotificationOverlayDetected += OnExternalNotificationOverlayDetected;
        _statusBoard.Changed += OnStatusBoardChanged;
        _statusBoard.ItemUpserted += OnStatusBoardItemUpserted;
        _screenRecorder.ElapsedUpdated += OnRecordingElapsedUpdated;
        _quickControls.StateChanged += OnQuickControlsStateChanged;

        ApplyRoundedClip(ExpandedArtClipHost, 66f, 66f, 14f);
        ApplyRoundedClip(CollapsedArtImage, 22f, 22f, 6f);

        Activated += OnFirstActivated;
        Closed += OnWindowClosed;

        if (_enableSystemIntegration)
        {
            InitializeSystemServices(initial);
        }
    }

    public GlobalHotkeyManager? HotkeyManager => _hotkeyManager;

    internal bool IsAcrylicMaskActive => _acrylicBackdrop.IsMaskActive;
    internal bool IsLiquidGlassShaderActive => _acrylicBackdrop.IsLiquidGlassShaderActive;
    internal string? AcrylicMaskError => _acrylicBackdrop.LastMaskError;
    internal string? AcrylicTintUpdateError => _acrylicBackdrop.LastTintUpdateError;
    internal uint AcrylicEffectRebuildCount => _acrylicBackdrop.EffectRebuildCount;
    internal string AcrylicMaskSurfaceSize =>
        $"{(int)_acrylicBackdrop.MaskSurfaceSourceSize.X}x{(int)_acrylicBackdrop.MaskSurfaceSourceSize.Y}";

    internal FrameworkElement GetPreviewElement() => RootCanvas;

    internal async Task SetPreviewStateAsync(
        MediaTrackInfo track,
        LyricsResult lyrics,
        bool expanded,
        bool lyricsOpen,
        IslandShape shape,
        IslandTheme theme,
        IslandTab tab = IslandTab.Media,
        PrivacyStatusInfo? privacyOverride = null,
        BatteryStatusInfo? batteryOverride = null,
        SystemNotificationItem? notificationBannerOverride = null,
        IReadOnlyList<SystemNotificationItem>? notificationHistoryOverride = null,
        IReadOnlyList<BuildOrAgentStatusItem>? statusBoardOverride = null)
    {
        _settingsService.Update(s =>
        {
            s.Shape = shape;
            s.Theme = theme;
        });

        _activeFlyoutKind = null;
        _isToastVisible = false;
        _activeNotification = null;
        _isSlidingOut = false;
        _isHidden = false;
        RootCanvas.Opacity = 1.0;

        if (notificationHistoryOverride is not null)
        {
            _previewNotifications.Clear();
            _previewNotifications.AddRange(notificationHistoryOverride);
            _hasUnreadNotifications = notificationHistoryOverride.Count > 0;
        }

        if (statusBoardOverride is not null)
        {
            _previewStatusItems.Clear();
            _previewStatusItems.AddRange(statusBoardOverride);
        }

        _currentTrack = track;
        _currentLyrics = lyrics;
        _loadedLyricsKey = track.CacheKey;

        _isLyricsOpen = lyricsOpen;
        LyricsDrawer.Visibility = lyricsOpen ? Visibility.Visible : Visibility.Collapsed;

        var resolvedPrivacy = privacyOverride ?? PrivacyStatusInfo.Idle;
        _privacyStatus = resolvedPrivacy;
        ApplyPrivacyUi(resolvedPrivacy);

        if (batteryOverride is not null)
        {
            ApplyBatteryUi(batteryOverride);
        }

        SetExpanded(expanded);
        SelectTab(tab);
        await ApplyTrackToUiAsync(track);
        RenderLyricsList(lyrics);
        if (lyrics.HasSyncedLyrics)
        {
            UpdateActiveLyricLine(track.Position);
        }
        RefreshClipboardListUi();
        RefreshNotificationsListUi();
        RefreshToolsStatusListUi();
        ApplyVisualSettings(_settingsService.Current, syncGeometry: false);
        if (!expanded && notificationBannerOverride is not null)
        {
            ShowIncomingNotificationBanner(notificationBannerOverride, isPreview: true);
        }
        UpdateTargetGeometry(animate: false);
        RootCanvas.UpdateLayout();
    }

    private void InitializeSystemServices(IslandSettings settings)
    {
        _coreAudioService.Initialize();
        _volumeKeyHook.SetEnabled(settings.SuppressNativeVolumeFlyout);
        _notificationService.SetEnabled(settings.ShowSystemNotifications);
        _externalNotificationService.Configure(
            settings.RedirectExternalNotificationPopups,
            settings.ShowSystemNotifications);
        _overlaySuppressor.Configure(
            settings.SuppressNativeVolumeFlyout,
            settings.SuppressDefaultNotificationBanners,
            settings.RedirectExternalNotificationPopups);
        _localServer.Configure(settings.EnableLocalServer, settings.LocalServerPort);
        _agentMonitor.SetEnabled(settings.MonitorAiAgents);
        UpdateLocalEndpointUi(settings);
        SyncWallpaperState(settings);
        _ = InitializeQuickControlsAsync();
        UpdateQuickControlsTilesUi();

        var (volPct, volMuted) = _coreAudioService.GetSpeakerState();
        UpdateSpeakerUi(volPct, volMuted);

        var (micPct, micMuted, _) = _coreAudioService.GetMicState();
        UpdateMicUi(micPct, micMuted);

        var bright = _brightnessService.InitializeAndGetPercent();
        UpdateBrightnessUi(bright, _brightnessService.IsSupported);

        var bat = _batteryService.Refresh(emitFlyoutOnTransition: false);
        ApplyBatteryUi(bat);

        var priv = _privacyService.Refresh();
        _privacyStatus = priv;
        ApplyPrivacyUi(priv);

        _ = InitializeMediaAsync();
    }

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_didReapplyAfterActivate)
        {
            return;
        }
        _didReapplyAfterActivate = true;
        IslandWindowInterop.ConfigureOverlayWindow(this);
        ApplyCurrentGeometryToWindow();
    }

    private void ConfigureWindowAndManagers()
    {
        IslandWindowInterop.ConfigureOverlayWindow(this);

        var hwnd = IslandWindowInterop.GetHwnd(this);
        if (!_enableSystemIntegration)
        {
            return;
        }

        _hotkeyManager = new GlobalHotkeyManager(hwnd);
        _hotkeyManager.ApplyHotkeys(_settingsService.Current.Hotkeys);
        _hotkeyManager.HotkeyPressed += OnHotkeyPressed;
        _hotkeyManager.TrayLeftClicked += (_, _) => _dispatcher.TryEnqueue(ToggleExpanded);
        _hotkeyManager.TrayRightClicked += (_, _) => _dispatcher.TryEnqueue(() => _trayManager?.ShowContextMenu());
        _hotkeyManager.DisplayMetricsChanged += (_, _) => _dispatcher.TryEnqueue(() =>
        {
            SyncImmediateWindowGeometry();
            if (!_isHidden)
            {
                IslandWindowInterop.EnsureTopmost(this);
            }
            _wallpaperWindow?.Reposition();
        });
        _hotkeyManager.WakeRequested += (_, _) => _dispatcher.TryEnqueue(OpenSettingsWindow);
        _hotkeyManager.ClipboardUpdated += (_, _) =>
        {
            var printScreenPressed = (Win32Native.GetAsyncKeyState(Win32Native.VK_SNAPSHOT) & 0x8001) != 0;
            _dispatcher.TryEnqueue(() =>
            {
                CheckClipboardForExternalScreenshot(printScreenPressed);
                _ = _clipboardMonitor.OnClipboardUpdatedAsync();
            });
        };
        _hotkeyManager.PowerStatusChanged += (_, _) => _dispatcher.TryEnqueue(() => _batteryService.Refresh(emitFlyoutOnTransition: true));

        if (_hotkeyManager.LastErrors.Count > 0)
        {
            _dispatcher.TryEnqueue(() => ShowToast($"{_hotkeyManager.LastErrors.Count} hotkey conflict(s)"));
        }

        _trayManager = new TrayIconManager(hwnd);
        _trayManager.ToggleIslandRequested += (_, _) => _dispatcher.TryEnqueue(ToggleExpanded);
        _trayManager.ToggleVisibilityRequested += (_, _) => _dispatcher.TryEnqueue(ToggleVisibility);
        _trayManager.OpenSettingsRequested += (_, _) => _dispatcher.TryEnqueue(OpenSettingsWindow);
        _trayManager.ExitRequested += (_, _) => _dispatcher.TryEnqueue(ExitApplication);
    }

    private void StartTimers()
    {
        _hoverOpenTimer = _dispatcher.CreateTimer();
        _hoverOpenTimer.IsRepeating = false;
        _hoverOpenTimer.Tick += (_, _) =>
        {
            if (_isPointerInside && !_isExpanded && !_isHidden)
            {
                SetExpanded(true);
            }
        };

        _hoverCloseTimer = _dispatcher.CreateTimer();
        _hoverCloseTimer.IsRepeating = false;
        _hoverCloseTimer.Tick += (_, _) =>
        {
            if (!_isPointerInside && _isExpanded && !_isPinnedOpen)
            {
                SetExpanded(false);
            }
        };

        _toastTimer = _dispatcher.CreateTimer();
        _toastTimer.IsRepeating = false;
        _toastTimer.Tick += (_, _) =>
        {
            _isToastVisible = false;
            ActionToastPill.Visibility = Visibility.Collapsed;
            UpdateCollapsedStateUi();
            ApplyPrivacyUi(_privacyStatus);
            UpdateTargetGeometry(animate: true);
            EvaluateAutoVisibility();
        };

        _flyoutTimer = _dispatcher.CreateTimer();
        _flyoutTimer.IsRepeating = false;
        _flyoutTimer.Tick += (_, _) =>
        {
            _activeFlyoutKind = null;
            UpdateCollapsedStateUi();
            ApplyPrivacyUi(_privacyStatus);
            UpdateTargetGeometry(animate: true);
            EvaluateAutoVisibility();
        };

        _notificationTimer = _dispatcher.CreateTimer();
        _notificationTimer.IsRepeating = false;
        _notificationTimer.Tick += (_, _) =>
        {
            _activeNotification = null;
            CollapsedSubtitleText.Visibility = Visibility.Collapsed;
            UpdateCollapsedStateUi();
            ApplyPrivacyUi(_privacyStatus);
            UpdateTargetGeometry(animate: true);
            EvaluateAutoVisibility();
        };

        _tickTimer = _dispatcher.CreateTimer();
        _tickTimer.Interval = TimeSpan.FromMilliseconds(1000);
        _tickTimer.Tick += (_, _) => OnPeriodicTick();
        _tickTimer.Start();

        if (_enableSystemIntegration)
        {
            _privacyPollTimer = _dispatcher.CreateTimer();
            _privacyPollTimer.Interval = TimeSpan.FromMilliseconds(500);
            _privacyPollTimer.Tick += (_, _) =>
            {
                if (Interlocked.CompareExchange(ref _privacyPollInFlight, 1, 0) == 0)
                {
                    _ = Task.Run(() =>
                    {
                        try
                        {
                            _privacyService.Refresh();
                        }
                        finally
                        {
                            Volatile.Write(ref _privacyPollInFlight, 0);
                        }
                    });
                }

                _batteryPollCounter = (_batteryPollCounter + 1) % 20;
                if (_batteryPollCounter == 0)
                {
                    _batteryService.Refresh(emitFlyoutOnTransition: true);
                }
            };
            _privacyPollTimer.Start();

            _visibilityPollTimer = _dispatcher.CreateTimer();
            _visibilityPollTimer.Interval = TimeSpan.FromMilliseconds(180);
            _visibilityPollTimer.Tick += (_, _) => EvaluateAutoVisibility();
            _visibilityPollTimer.Start();

            _toastSuppressSweepTimer = _dispatcher.CreateTimer();
            _toastSuppressSweepTimer.Interval = TimeSpan.FromMilliseconds(75);
            _toastSuppressSweepTimer.Tick += (_, _) =>
            {
                if (_settingsService.Current.SuppressDefaultNotificationBanners ||
                    _settingsService.Current.RedirectExternalNotificationPopups)
                {
                    _overlaySuppressor.ScanAndSuppressVisibleOverlays();
                }

                _toastSuppressSweepsRemaining--;
                if (_toastSuppressSweepsRemaining <= 0)
                {
                    _toastSuppressSweepTimer?.Stop();
                }
            };
        }

        var initTime = DateTime.Now.ToString("HH:mm:ss");
        _lastClockText = initTime;
        IdleOnlyClockText.Text = initTime;
        IdleOnlyClockShadowText.Text = initTime;
    }

    private async Task InitializeMediaAsync()
    {
        try
        {
            await _mediaService.InitializeAsync();
        }
        catch
        {
        }
    }

    private void OnSettingsChanged(object? sender, IslandSettings updated)
    {
        _dispatcher.TryEnqueue(() =>
        {
            var prev = _lastAppliedSettings;
            if (prev is null || !AreHotkeysEqual(prev.Hotkeys, updated.Hotkeys))
            {
                _hotkeyManager?.ApplyHotkeys(updated.Hotkeys);
            }

            if (_enableSystemIntegration)
            {
                if (prev is null || prev.SuppressNativeVolumeFlyout != updated.SuppressNativeVolumeFlyout)
                {
                    _volumeKeyHook.SetEnabled(updated.SuppressNativeVolumeFlyout);
                }

                if (prev is null || prev.ShowSystemNotifications != updated.ShowSystemNotifications)
                {
                    _notificationService.SetEnabled(updated.ShowSystemNotifications);
                }

                if (prev is null ||
                    prev.RedirectExternalNotificationPopups != updated.RedirectExternalNotificationPopups ||
                    prev.ShowSystemNotifications != updated.ShowSystemNotifications)
                {
                    _externalNotificationService.Configure(
                        updated.RedirectExternalNotificationPopups,
                        updated.ShowSystemNotifications);
                }

                if (prev is null ||
                    prev.SuppressNativeVolumeFlyout != updated.SuppressNativeVolumeFlyout ||
                    prev.SuppressDefaultNotificationBanners != updated.SuppressDefaultNotificationBanners ||
                    prev.RedirectExternalNotificationPopups != updated.RedirectExternalNotificationPopups)
                {
                    _overlaySuppressor.Configure(
                        updated.SuppressNativeVolumeFlyout,
                        updated.SuppressDefaultNotificationBanners,
                        updated.RedirectExternalNotificationPopups);
                }

                if (prev is null ||
                    prev.EnableLocalServer != updated.EnableLocalServer ||
                    prev.LocalServerPort != updated.LocalServerPort)
                {
                    _localServer.Configure(updated.EnableLocalServer, updated.LocalServerPort);
                }

                if (prev is null || prev.MonitorAiAgents != updated.MonitorAiAgents)
                {
                    _agentMonitor.SetEnabled(updated.MonitorAiAgents);
                }

                if (prev is null || DidWallpaperSettingsChange(prev, updated))
                {
                    SyncWallpaperState(updated);
                }
            }

            if (prev is null ||
                prev.EnableLocalServer != updated.EnableLocalServer ||
                prev.LocalServerPort != updated.LocalServerPort)
            {
                UpdateLocalEndpointUi(updated);
            }

            if (prev is null ||
                prev.EnableVideoWallpaper != updated.EnableVideoWallpaper ||
                prev.ShowSystemNotifications != updated.ShowSystemNotifications)
            {
                UpdateQuickControlsTilesUi();
            }

            var geometryOrThemeChanged = prev is null || DidGeometryOrThemeChange(prev, updated);
            var visualOrGlassChanged = prev is null || geometryOrThemeChanged || DidGlassOpticsChange(prev, updated);
            if (visualOrGlassChanged)
            {
                ApplyVisualSettings(updated, syncGeometry: geometryOrThemeChanged);
            }

            if (prev is null || prev.ShowPrivacyDots != updated.ShowPrivacyDots || geometryOrThemeChanged)
            {
                ApplyPrivacyUi(_privacyStatus);
            }

            _lastAppliedSettings = updated.Clone();
        });
    }

    private static bool AreHotkeysEqual(
        IReadOnlyDictionary<HotkeyAction, string> a,
        IReadOnlyDictionary<HotkeyAction, string> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        foreach (var (k, v) in a)
        {
            if (!b.TryGetValue(k, out var bv) || !string.Equals(v, bv, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool DidWallpaperSettingsChange(IslandSettings prev, IslandSettings next) =>
        prev.EnableVideoWallpaper != next.EnableVideoWallpaper ||
        !string.Equals(prev.VideoWallpaperPath, next.VideoWallpaperPath, StringComparison.Ordinal) ||
        prev.MuteVideoWallpaper != next.MuteVideoWallpaper ||
        prev.WallpaperGrayscale != next.WallpaperGrayscale ||
        Math.Abs(prev.WallpaperSaturationPercent - next.WallpaperSaturationPercent) >= 0.01 ||
        Math.Abs(prev.WallpaperRedPercent - next.WallpaperRedPercent) >= 0.01 ||
        Math.Abs(prev.WallpaperGreenPercent - next.WallpaperGreenPercent) >= 0.01 ||
        Math.Abs(prev.WallpaperBluePercent - next.WallpaperBluePercent) >= 0.01 ||
        Math.Abs(prev.WallpaperHueDegrees - next.WallpaperHueDegrees) >= 0.01 ||
        Math.Abs(prev.WallpaperBrightnessPercent - next.WallpaperBrightnessPercent) >= 0.01 ||
        Math.Abs(prev.WallpaperContrastPercent - next.WallpaperContrastPercent) >= 0.01;

    private static bool DidGeometryOrThemeChange(IslandSettings prev, IslandSettings next) =>
        prev.Shape != next.Shape ||
        prev.Theme != next.Theme ||
        prev.ShowPrivacyDots != next.ShowPrivacyDots ||
        prev.ShowQuickControlsBrightness != next.ShowQuickControlsBrightness ||
        prev.ShowQuickControlsPowerModes != next.ShowQuickControlsPowerModes ||
        Math.Abs(prev.IslandTopOffsetDip - next.IslandTopOffsetDip) >= 0.01 ||
        Math.Abs(prev.ScalePercent - next.ScalePercent) >= 0.01 ||
        !string.Equals(prev.FontFamily, next.FontFamily, StringComparison.Ordinal) ||
        Math.Abs(prev.FontSize - next.FontSize) >= 0.01;

    private static bool DidGlassOpticsChange(IslandSettings prev, IslandSettings next) =>
        Math.Abs(prev.GlassOpacityPercent - next.GlassOpacityPercent) >= 0.01 ||
        Math.Abs(prev.GlassBlurPercent - next.GlassBlurPercent) >= 0.01;

    // Keep near-transparent black (not white) so hit-testing and offline previews work with zero white edge fringe.
    private static readonly SolidColorBrush LiquidGlassShellFillBrush = new(Color.FromArgb(4, 0, 0, 0));
    private static readonly SolidColorBrush PureBlackShellFillBrush = new(Color.FromArgb(248, 6, 7, 10));

    private void ApplyVisualSettings(IslandSettings settings, bool syncGeometry = true)
    {
        if (!ReferenceEquals(SystemBackdrop, _acrylicBackdrop))
        {
            SystemBackdrop = _acrylicBackdrop;
        }

        var isNotch = settings.Shape == IslandShape.Notch;
        CollapsedView.Padding = isNotch ? new Thickness(7, 4, 7, 4) : new Thickness(12, 4, 12, 4);

        if (settings.Theme == IslandTheme.LiquidGlass)
        {
            UpdateGlassTintFromTrack(settings);
            _acrylicBackdrop.SetGlassEnabled(true);
            // Keep a virtually invisible non-zero XAML fill so hit-testing and offline RenderTargetBitmap silhouettes still detect the pill interior,
            // while AlwaysActiveAcrylicBackdrop + LiquidGlassLensRenderer render the borderless DWM refractive crystal glass.
            IslandShell.Background = isNotch ? null : LiquidGlassShellFillBrush;
            IslandShell.BorderBrush = null;
            IslandShell.BorderThickness = new Thickness(0);
            NotchSurfacePath.Visibility = isNotch ? Visibility.Visible : Visibility.Collapsed;
            NotchSurfacePath.Fill = LiquidGlassShellFillBrush;
            NotchStrokePath.Visibility = Visibility.Collapsed;
            NotchStrokePath.Stroke = null;
            AccentAmbientOverlay.Opacity = IsMediaActive && _activeTab == IslandTab.Media ? 0.14 : 0.0;
            LiquidGlassRimImage.Visibility = Visibility.Visible;
        }
        else
        {
            _acrylicBackdrop.SetGlassEnabled(false);
            UpdateMediaAmbientVisibility(settings);
            IslandShell.Background = isNotch ? null : PureBlackShellFillBrush;
            IslandShell.BorderBrush = null;
            IslandShell.BorderThickness = new Thickness(0);
            NotchSurfacePath.Visibility = isNotch ? Visibility.Visible : Visibility.Collapsed;
            NotchSurfacePath.Fill = PureBlackShellFillBrush;
            NotchStrokePath.Visibility = Visibility.Collapsed;
            NotchStrokePath.Stroke = null;
            LiquidGlassRimImage.Visibility = Visibility.Collapsed;
        }

        UpdateThemeIcons(settings);
        ApplyTypographySettings(settings);
        ApplyQuickControlsLayout(settings);
        if (syncGeometry)
        {
            UpdateTargetGeometry(animate: false);
            SyncImmediateWindowGeometry();
        }
    }

    private void ApplyTypographySettings(IslandSettings settings)
    {
        if (string.Equals(_lastTypographyFontFamily, settings.FontFamily, StringComparison.Ordinal) &&
            !double.IsNaN(_lastTypographyFontSize) &&
            Math.Abs(_lastTypographyFontSize - settings.FontSize) < 0.01)
        {
            return;
        }

        _currentFontFamily = SystemFontProvider.CreateFontFamily(settings.FontFamily);
        _currentFontScale = Math.Clamp(settings.FontSize, 10.0, 24.0) / IslandSettings.DefaultFontSize;
        _cachedClipboardHeaderWidthDip = double.NaN;

        ApplyTypographyRecursive(IslandShell, new HashSet<DependencyObject>());
        foreach (var slot in _clipboardCardCache.Values)
        {
            ApplyTypographyToClipboardCard(slot);
        }

        // Keep dynamically highlighted lyric line consistent with active/inactive baseline.
        for (var i = 0; i < _lyricEntries.Count; i++)
        {
            var entry = _lyricEntries[i];
            var baseSize = i == _activeLyricIndex ? 14.5 : 13.5;
            entry.Text.FontFamily = _currentFontFamily;
            entry.Text.FontSize = ScaleTypographySize(baseSize);
            entry.Text.SetValue(BaselineFontSizeProperty, baseSize);
        }

        RefreshIdleClockMetrics();

        _lastTypographyFontFamily = settings.FontFamily;
        _lastTypographyFontSize = settings.FontSize;
    }

    private void RefreshIdleClockMetrics()
    {
        if (IdleOnlyClockText.Visibility != Visibility.Visible)
        {
            return;
        }

        IdleOnlyClockText.Measure(new Windows.Foundation.Size(600, 160));
        if (IdleOnlyClockText.DesiredSize.Width > 1 && IdleOnlyClockText.DesiredSize.Height > 1)
        {
            _measuredIdleTextWidth = IdleOnlyClockText.DesiredSize.Width;
            _measuredIdleTextHeight = IdleOnlyClockText.DesiredSize.Height;
        }
    }

    private double ScaleTypographySize(double baseSize)
    {
        double factor;
        if (_currentFontScale <= 1.0 || baseSize >= 13.0)
        {
            factor = _currentFontScale;
        }
        else if (baseSize <= 11.5)
        {
            // Keep compact chrome labels readable while preventing fixed chips/badges from overflowing.
            factor = 1.0 + (_currentFontScale - 1.0) * 0.48;
        }
        else
        {
            factor = 1.0 + (_currentFontScale - 1.0) * 0.72;
        }

        return Math.Clamp(Math.Round(baseSize * factor, 1), 8.0, 30.0);
    }

    private void ApplyTypographyRecursive(DependencyObject root, HashSet<DependencyObject> visited)
    {
        if (!visited.Add(root))
        {
            return;
        }

        if (root is FontIcon or SymbolIcon)
        {
            return;
        }

        if (root is TextBlock tb)
        {
            var baseSize = GetOrCaptureBaselineFontSize(tb, tb.FontSize);
            tb.FontFamily = _currentFontFamily;
            tb.FontSize = ScaleTypographySize(baseSize);
            return;
        }

        if (root is Control ctrl && IsNonIconTextControl(ctrl))
        {
            var baseSize = GetOrCaptureBaselineFontSize(ctrl, ctrl.FontSize);
            ctrl.FontFamily = _currentFontFamily;
            ctrl.FontSize = ScaleTypographySize(baseSize);
        }

        if (ReferenceEquals(root, ClipboardItemsPanel))
        {
            return;
        }

        if (root is Panel panel)
        {
            foreach (var child in panel.Children)
            {
                ApplyTypographyRecursive(child, visited);
            }
        }
        else if (root is Border border && border.Child is not null)
        {
            ApplyTypographyRecursive(border.Child, visited);
        }
        else if (root is ContentControl contentControl && contentControl.Content is DependencyObject contentObj)
        {
            ApplyTypographyRecursive(contentObj, visited);
        }
        else if (root is ScrollViewer scrollViewer && scrollViewer.Content is DependencyObject scrollObj)
        {
            ApplyTypographyRecursive(scrollObj, visited);
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            ApplyTypographyRecursive(VisualTreeHelper.GetChild(root, i), visited);
        }
    }

    private static bool IsNonIconTextControl(Control ctrl)
    {
        if (ctrl.FontFamily?.Source is string source &&
            (source.Contains("Icons", StringComparison.OrdinalIgnoreCase) ||
             source.Contains("MDL2", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return ctrl is Button { Content: string } or TextBox;
    }

    private static readonly SolidColorBrush DockActiveBrush = new(Color.FromArgb(255, 255, 255, 255));
    private static readonly SolidColorBrush DockInactiveBrush = new(Color.FromArgb(128, 255, 255, 255));
    private static readonly SolidColorBrush ThemeToggleGlassBrush = new(Color.FromArgb(46, 255, 255, 255));
    private static readonly SolidColorBrush ThemeToggleBlackBrush = new(Color.FromArgb(24, 255, 255, 255));
    private static readonly SolidColorBrush ThemeGlyphBlackBrush = new(Color.FromArgb(196, 255, 255, 255));
    private static readonly SolidColorBrush RecordingDotRedBrush = new(Color.FromArgb(255, 244, 63, 94));
    private static readonly SolidColorBrush RecordingDotAgentBrush = new(Color.FromArgb(255, 167, 139, 250));

    private void UpdateThemeIcons(IslandSettings settings)
    {
        ApplyDockIconState(TabMediaGlyph, TabMediaSelectedDot, _activeTab == IslandTab.Media);
        ApplyDockIconState(TabNotificationsGlyph, TabNotificationsSelectedDot, _activeTab == IslandTab.Notifications);
        TabClipboardPath.Stroke = _activeTab == IslandTab.Clipboard ? DockActiveBrush : DockInactiveBrush;
        TabClipboardSelectedDot.Visibility = _activeTab == IslandTab.Clipboard ? Visibility.Visible : Visibility.Collapsed;
        ApplyDockIconState(TabControlsGlyph, TabControlsSelectedDot, _activeTab == IslandTab.Controls);
        TabToolsPath.Fill = _activeTab == IslandTab.Tools ? DockActiveBrush : DockInactiveBrush;
        TabToolsSelectedDot.Visibility = _activeTab == IslandTab.Tools ? Visibility.Visible : Visibility.Collapsed;
        ApplyDockIconState(TabCallsGlyph, TabCallsSelectedDot, _activeTab == IslandTab.Calls);

        LyricsToggleButton.Visibility = _activeTab == IslandTab.Media ? Visibility.Visible : Visibility.Collapsed;
        ApplyDockIconState(LyricsGlyph, LyricsSelectedDot, _isLyricsOpen);
        ApplyDockIconState(ShapeGlyph, ShapeSelectedDot, settings.Shape == IslandShape.Notch);
        ApplyDockIconState(PinGlyph, PinSelectedDot, _isPinnedOpen);

        ThemeToggleButton.Background = settings.Theme == IslandTheme.LiquidGlass
            ? ThemeToggleGlassBrush
            : ThemeToggleBlackBrush;
        ThemeGlyph.Foreground = settings.Theme == IslandTheme.LiquidGlass
            ? DockActiveBrush
            : ThemeGlyphBlackBrush;

        TabNotificationsUnreadDot.Visibility = _hasUnreadNotifications && _activeTab != IslandTab.Notifications
            ? Visibility.Visible
            : Visibility.Collapsed;

        var toolsActive = _screenRecorder.IsRecording ||
                          GetToolsStatusItems().Any(static s => s.State == AgentRunState.Running);
        TabToolsActiveDot.Visibility = toolsActive ? Visibility.Visible : Visibility.Collapsed;
        TabToolsActiveDot.Fill = _screenRecorder.IsRecording
            ? RecordingDotRedBrush
            : RecordingDotAgentBrush;
    }

    private static void ApplyDockIconState(FontIcon icon, Border selectedDot, bool isActive)
    {
        icon.Foreground = isActive ? DockActiveBrush : DockInactiveBrush;
        selectedDot.Visibility = isActive ? Visibility.Visible : Visibility.Collapsed;
    }

    // ===================== MEDIA & LYRICS =====================

    private void OnMediaTrackChanged(object? sender, MediaTrackInfo track)
    {
        _dispatcher.TryEnqueue(async () =>
        {
            var previousKey = _currentTrack.CacheKey;
            _currentTrack = track;

            await ApplyTrackToUiAsync(track);

            if (track.HasTrack && !string.Equals(previousKey, track.CacheKey, StringComparison.Ordinal))
            {
                _loadedLyricsKey = string.Empty;
                if (_isLyricsOpen || (_isExpanded && _activeTab == IslandTab.Media))
                {
                    _ = FetchLyricsForCurrentTrackAsync();
                }
            }
            else if (!track.HasTrack)
            {
                _loadedLyricsKey = string.Empty;
                _currentLyrics = LyricsResult.Empty(string.Empty);
                RenderLyricsList(_currentLyrics);
            }
        });
    }

    private async Task ApplyTrackToUiAsync(MediaTrackInfo track)
    {
        var mediaActive = IsMediaActive;
        var mediaActivationChanged = mediaActive != _wasMediaActiveForTrack;
        _wasMediaActiveForTrack = mediaActive;

        var palette = track.Palette;
        if (!Equals(_appliedPalette, palette) || mediaActivationChanged)
        {
            _appliedPalette = palette;
            var vibrantAccent = LiftVibrantAccent(palette.Accent);
            var artistTint = TintMutedArtist(vibrantAccent);
            var tintColor = Color.FromArgb(228, palette.SurfaceTint.R, palette.SurfaceTint.G, palette.SurfaceTint.B);
            var secondaryColor = Color.FromArgb(255, palette.Secondary.R, palette.Secondary.G, palette.Secondary.B);

            _waveformPlayedBrush = new SolidColorBrush(vibrantAccent);

            var badgeLum = (0.299 * vibrantAccent.R + 0.587 * vibrantAccent.G + 0.114 * vibrantAccent.B) / 255.0;
            ExpandedSourceBadge.Background = new SolidColorBrush(vibrantAccent);
            ExpandedSourceBadgeGlyph.Foreground = badgeLum > 0.62
                ? new SolidColorBrush(Color.FromArgb(255, 18, 12, 18))
                : new SolidColorBrush(Color.FromArgb(255, 255, 255, 255));
            ExpandedSourceBadgeGlyph.Glyph = "\uEC4F";
            ExpandedSourceBadge.Visibility = mediaActive ? Visibility.Visible : Visibility.Collapsed;

            AccentAmbientOverlay.Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(0, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(52, palette.SurfaceTint.R, palette.SurfaceTint.G, palette.SurfaceTint.B), Offset = 0.0 },
                    new GradientStop { Color = Color.FromArgb(145, 14, 12, 20), Offset = 0.48 },
                    new GradientStop { Color = Color.FromArgb(224, 8, 8, 14), Offset = 1.0 }
                }
            };

            LyricsDrawer.Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(0.2, 1),
                GradientStops =
                {
                    new GradientStop { Color = tintColor, Offset = 0.0 },
                    new GradientStop { Color = Color.FromArgb(236, (byte)(palette.SurfaceTint.R / 2), (byte)(palette.SurfaceTint.G / 2), (byte)(palette.SurfaceTint.B / 2)), Offset = 1.0 }
                }
            };

            EqBar1.Fill = new SolidColorBrush(vibrantAccent);
            EqBar2.Fill = new SolidColorBrush(secondaryColor);
            EqBar3.Fill = new SolidColorBrush(vibrantAccent);
            EqBar4.Fill = new SolidColorBrush(secondaryColor);

            if (mediaActive)
            {
                TrackArtistText.Foreground = new SolidColorBrush(artistTint);
            }

            UpdateGlassTintFromTrack();
        }

        UpdateThemeIcons(_settingsService.Current);
        UpdateHeaderBadgeText();

        if (mediaActive)
        {
            CollapsedIdleGlyph.Glyph = "\uE8D6";
            TrackTitleText.Text = track.Title;
            TrackArtistText.Text = string.IsNullOrWhiteSpace(track.Artist) ? track.SourceAppName : track.Artist;
            TrackAlbumText.Visibility = Visibility.Collapsed;

            var isPlaying = track.PlaybackState == MediaPlaybackState.Playing;
            PlayIconPath.Visibility = isPlaying ? Visibility.Collapsed : Visibility.Visible;
            PauseIconPanel.Visibility = isPlaying ? Visibility.Visible : Visibility.Collapsed;

            if (!string.Equals(_waveformSeedKey, track.CacheKey, StringComparison.Ordinal))
            {
                RebuildWaveformWeights(track.CacheKey);
            }

            var thumbChanged = !ReferenceEquals(_appliedThumbnailBytes, track.ThumbnailBytes) ||
                               !string.Equals(_appliedMediaVisualKey, track.CacheKey, StringComparison.Ordinal);

            if (thumbChanged)
            {
                _appliedMediaVisualKey = track.CacheKey;
                _appliedThumbnailBytes = track.ThumbnailBytes;

                if (track.ThumbnailBytes is { Length: > 0 })
                {
                    var expectedKey = track.CacheKey;
                    var expectedBytes = track.ThumbnailBytes;
                    var bitmap = await DecodeBitmapImageAsync(expectedBytes, decodePixelWidth: 160);
                    if (bitmap is not null && ReferenceEquals(_currentTrack.ThumbnailBytes, expectedBytes))
                    {
                        CollapsedArtImage.Source = bitmap;
                        ExpandedArtImage.Source = bitmap;
                        ExpandedArtImage.Visibility = Visibility.Visible;
                        ExpandedArtFallbackGlyph.Visibility = Visibility.Collapsed;
                    }

                    var ambientPixels = await BitmapColorExtractor.CreateBlurredAmbientPixelsAsync(expectedBytes);
                    if (ambientPixels is var (pixels, w, h) &&
                        string.Equals(_currentTrack.CacheKey, expectedKey, StringComparison.Ordinal) &&
                        ReferenceEquals(_currentTrack.ThumbnailBytes, expectedBytes))
                    {
                        var wb = new WriteableBitmap(w, h);
                        using (var pxStream = wb.PixelBuffer.AsStream())
                        {
                            await pxStream.WriteAsync(pixels, 0, pixels.Length);
                        }
                        wb.Invalidate();
                        AccentAmbientArtLayer.Background = new ImageBrush
                        {
                            ImageSource = wb,
                            Stretch = Stretch.UniformToFill
                        };
                    }
                    else if (ambientPixels is null)
                    {
                        AccentAmbientArtLayer.Background = null;
                    }
                }
                else
                {
                    ClearArtworkImages();
                }
            }
        }
        else
        {
            _appliedMediaVisualKey = string.Empty;
            _appliedThumbnailBytes = null;
            TrackTitleText.Text = "Nothing playing right now";
            TrackArtistText.Text = "Play music in Spotify, Chrome, Apple Music, or VLC";
            TrackArtistText.Foreground = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255));
            TrackAlbumText.Visibility = Visibility.Collapsed;
            PlayIconPath.Visibility = Visibility.Visible;
            PauseIconPanel.Visibility = Visibility.Collapsed;
            RebuildWaveformWeights(string.Empty);
            ClearArtworkImages();
        }

        UpdateMediaAmbientVisibility();
        UpdateCollapsedStateUi();
        if (mediaActivationChanged)
        {
            UpdateTargetGeometry(animate: true);
        }
        UpdateTimelineUi();
        SyncRenderLoopState();
    }

    private void UpdateHeaderBadgeText()
    {
        var mediaTip = IsMediaActive ? $"Now Playing · {_currentTrack.SourceAppName}" : "Now Playing & Lyrics";
        SetToolTipIfChanged(TabMediaButton, ref _lastMediaTooltip, mediaTip);

        var clipTip = $"Clipboard History · {_clipboardStore.Count}";
        SetToolTipIfChanged(TabClipboardButton, ref _lastClipboardTooltip, clipTip);

        var callsTip = _privacyStatus.AnyActive
            ? PrivacyStatusFormatter.FormatDetailedTooltip(_privacyStatus)
            : "Calls, Mic Mute & Camera Mirror";
        SetToolTipIfChanged(TabCallsButton, ref _lastCallsTooltip, callsTip);

        var notifCount = GetNotificationItems().Count;
        var notifTip = notifCount > 0 ? $"Notifications · {notifCount}" : "System Notifications";
        SetToolTipIfChanged(TabNotificationsButton, ref _lastNotifTooltip, notifTip);

        string toolsTip;
        if (_screenRecorder.IsRecording)
        {
            toolsTip = $"Recording · {FormatTime(_recordingElapsed)}";
        }
        else
        {
            var runningCount = GetToolsStatusItems().Count(static i => i.State == AgentRunState.Running);
            toolsTip = runningCount > 0 ? $"Capture & AI Agents ({runningCount} active)" : "Capture, Record, Color Picker & AI Agents";
        }
        SetToolTipIfChanged(TabToolsButton, ref _lastToolsTooltip, toolsTip);
    }

    private static void SetToolTipIfChanged(DependencyObject target, ref string? cachedValue, string nextValue)
    {
        if (!string.Equals(cachedValue, nextValue, StringComparison.Ordinal))
        {
            cachedValue = nextValue;
            ToolTipService.SetToolTip(target, nextValue);
        }
    }

    private void UpdateGlassTintFromTrack(IslandSettings? settingsOverride = null)
    {
        var settings = settingsOverride ?? _settingsService.Current;
        var opacityNorm = (float)Math.Clamp(settings.GlassOpacityPercent / 100.0, 0.0, 1.0);
        var blurNorm = (float)Math.Clamp(settings.GlassBlurPercent / 100.0, 0.0, 1.0);

        UpdateMediaAmbientVisibility(settings);

        Color? mediaAccent = null;
        if (IsMediaActive)
        {
            var p = _currentTrack.Palette.SurfaceTint;
            mediaAccent = Color.FromArgb(255, p.R, p.G, p.B);
            var smokedR = (byte)Math.Clamp(Math.Round(14 + p.R * 0.45), 0, 255);
            var smokedG = (byte)Math.Clamp(Math.Round(18 + p.G * 0.45), 0, 255);
            var smokedB = (byte)Math.Clamp(Math.Round(28 + p.B * 0.45), 0, 255);
            var mediaAlpha = (byte)Math.Clamp(Math.Round(72 + opacityNorm * 108.0), 68, 188);
            var backdropGain = 0.54f - opacityNorm * 0.24f;
            _acrylicBackdrop.UpdateTint(
                Color.FromArgb(255, p.R, p.G, p.B),
                tintOpacity: Math.Clamp(0.12f + opacityNorm * 0.36f, 0f, 0.72f),
                luminosityOpacity: Math.Clamp(0.28f + opacityNorm * 0.44f, 0f, 0.85f),
                blurStrength: blurNorm,
                glassOverlayColor: Color.FromArgb(mediaAlpha, smokedR, smokedG, smokedB),
                saturationBoost: 1.72f,
                backdropLuminanceScale: backdropGain);
        }
        else
        {
            // Dark smoked obsidian glass + highlight compression keeps white text crisp even over pure #FFFFFF windows
            // while preserving rich translucent glow over dark/colorful desktop wallpapers.
            var glassAlpha = (byte)Math.Clamp(Math.Round(74 + opacityNorm * 116.0), 70, 195);
            var backdropGain = 0.58f - opacityNorm * 0.30f;
            _acrylicBackdrop.UpdateTint(
                Color.FromArgb(255, 14, 18, 28),
                tintOpacity: Math.Clamp(0.10f + opacityNorm * 0.36f, 0f, 0.68f),
                luminosityOpacity: Math.Clamp(0.26f + opacityNorm * 0.44f, 0f, 0.82f),
                blurStrength: blurNorm,
                glassOverlayColor: Color.FromArgb(glassAlpha, 14, 18, 28),
                saturationBoost: 1.70f + (1f - opacityNorm) * 0.16f,
                backdropLuminanceScale: backdropGain);
        }

        if (settings.Theme == IslandTheme.LiquidGlass && _animWidth > 2 && _animHeight > 2)
        {
            RefreshGlassLensSurface(settings, mediaAccent);
        }
    }

    private Color? ResolveMediaGlassAccent()
    {
        if (!IsMediaActive)
        {
            return null;
        }

        var p = _currentTrack.Palette.SurfaceTint;
        return Color.FromArgb(255, p.R, p.G, p.B);
    }

    private void RefreshGlassLensSurface(IslandSettings settings, Color? mediaAccent = null)
    {
        _glassLensRenderer.UpdateSurface(
            LiquidGlassRimImage,
            (float)_animWidth,
            (float)_animHeight,
            (float)_animRadius,
            settings.Shape == IslandShape.Notch,
            (float)(_lastDpiScale * 96.0),
            mediaAccent ?? ResolveMediaGlassAccent(),
            (float)_animEarDip);
    }

    private void UpdateMediaAmbientVisibility(IslandSettings? settingsOverride = null)
    {
        var settings = settingsOverride ?? _settingsService.Current;
        var active = _isExpanded && _activeTab == IslandTab.Media && IsMediaActive;
        AccentAmbientArtLayer.Opacity = active
            ? (settings.Theme == IslandTheme.LiquidGlass ? 0.68 : 0.44)
            : 0.0;
        AccentAmbientOverlay.Opacity = active
            ? (settings.Theme == IslandTheme.LiquidGlass ? 0.90 : 0.96)
            : 0.0;
    }

    private void ClearArtworkImages()
    {
        CollapsedArtImage.Source = null;
        CollapsedArtImage.Visibility = Visibility.Collapsed;
        CollapsedIdleGlyph.Visibility = Visibility.Visible;

        ExpandedArtImage.Source = null;
        ExpandedArtImage.Visibility = Visibility.Collapsed;
        ExpandedArtFallbackGlyph.Visibility = Visibility.Visible;

        AccentAmbientArtLayer.Background = null;
    }

    private static async Task<BitmapImage?> DecodeBitmapImageAsync(byte[] bytes, int decodePixelWidth = 0)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            var image = new BitmapImage();
            if (decodePixelWidth > 0)
            {
                image.DecodePixelType = DecodePixelType.Logical;
                image.DecodePixelWidth = decodePixelWidth;
            }
            await image.SetSourceAsync(stream);
            return image;
        }
        catch
        {
            return null;
        }
    }

    private async Task FetchLyricsForCurrentTrackAsync()
    {
        var track = _currentTrack;
        if (!track.HasTrack || string.Equals(_loadedLyricsKey, track.CacheKey, StringComparison.Ordinal))
        {
            return;
        }

        _lyricsCts?.Cancel();
        _lyricsCts?.Dispose();
        _lyricsCts = new CancellationTokenSource();
        var ct = _lyricsCts.Token;

        LyricsItemsPanel.Children.Clear();
        _lyricEntries.Clear();
        _activeLyricIndex = -1;

        LyricsStatusOverlay.Visibility = Visibility.Visible;
        LyricsLoadingRing.IsActive = true;
        LyricsLoadingRing.Visibility = Visibility.Visible;
        LyricsEmptyText.Text = "Searching LRCLIB...";

        try
        {
            var result = await _lrclibClient.GetLyricsAsync(track, ct);
            if (ct.IsCancellationRequested || !string.Equals(track.CacheKey, _currentTrack.CacheKey, StringComparison.Ordinal))
            {
                return;
            }

            _loadedLyricsKey = track.CacheKey;
            _currentLyrics = result;
            RenderLyricsList(result);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (!ct.IsCancellationRequested)
            {
                LyricsLoadingRing.IsActive = false;
                LyricsLoadingRing.Visibility = Visibility.Collapsed;
                LyricsEmptyText.Text = "Could not load lyrics from LRCLIB.";
                LyricsStatusOverlay.Visibility = Visibility.Visible;
            }
        }
    }

    private void RenderLyricsList(LyricsResult result)
    {
        LyricsItemsPanel.Children.Clear();
        _lyricEntries.Clear();
        _activeLyricIndex = -1;

        LyricsLoadingRing.IsActive = false;
        LyricsLoadingRing.Visibility = Visibility.Collapsed;

        if (!_currentTrack.HasTrack)
        {
            LyricsEmptyText.Text = "Play a song to view synced lyrics.";
            LyricsStatusOverlay.Visibility = Visibility.Visible;
            LyricsHintLabel.Text = "";
            return;
        }

        if (result.IsInstrumental)
        {
            LyricsEmptyText.Text = "Instrumental track";
            LyricsStatusOverlay.Visibility = Visibility.Visible;
            LyricsHintLabel.Text = "";
            return;
        }

        if (result.Lines.Count == 0)
        {
            LyricsEmptyText.Text = "No lyrics found on LRCLIB.";
            LyricsStatusOverlay.Visibility = Visibility.Visible;
            LyricsHintLabel.Text = "";
            return;
        }

        LyricsStatusOverlay.Visibility = Visibility.Collapsed;
        LyricsHintLabel.Text = result.HasSyncedLyrics ? "Click a line to jump" : "Plain lyrics";

        var accent = _currentTrack.Palette.Accent;
        var accentBrush = new SolidColorBrush(Color.FromArgb(255, accent.R, accent.G, accent.B));

        foreach (var line in result.Lines)
        {
            var displayText = line.IsInstrumental ? "♪" : line.Text;
            var textBlock = new TextBlock
            {
                Text = displayText,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = _currentFontFamily,
                FontSize = ScaleTypographySize(13.5),
                FontWeight = FontWeights.Normal,
                Foreground = new SolidColorBrush(Color.FromArgb(165, 255, 255, 255))
            };
            textBlock.SetValue(BaselineFontSizeProperty, 13.5);

            var indicator = new Border
            {
                Width = 3,
                Height = 14,
                CornerRadius = new CornerRadius(1.5),
                Background = accentBrush,
                Opacity = 0,
                VerticalAlignment = VerticalAlignment.Center
            };

            var rowGrid = new Grid { ColumnSpacing = 8 };
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(indicator, 0);
            Grid.SetColumn(textBlock, 1);
            rowGrid.Children.Add(indicator);
            rowGrid.Children.Add(textBlock);

            var lineButton = new Button
            {
                Content = rowGrid,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(6, 5, 6, 5),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(0, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                IsEnabled = line.IsSynced
            };

            if (line.IsSynced)
            {
                var seekTarget = line.Timestamp;
                lineButton.Click += async (_, _) => await _mediaService.SeekAsync(seekTarget);
            }

            LyricsItemsPanel.Children.Add(lineButton);
            _lyricEntries.Add(new LyricButtonEntry(lineButton, textBlock, indicator));
        }

        UpdateActiveLyricLine(_currentTrack.InterpolatePosition(DateTimeOffset.UtcNow));
    }

    // ===================== CLIPBOARD HISTORY =====================

    private static readonly FontFamily IconsFontFamily = new("Segoe Fluent Icons");
    private static readonly SolidColorBrush ClipCardBackgroundBrush = new(Color.FromArgb(235, 22, 24, 30));
    private static readonly SolidColorBrush ClipTransparentBrush = new(Color.FromArgb(0, 0, 0, 0));
    private static readonly SolidColorBrush ClipCardBorderBrush = new(Color.FromArgb(34, 255, 255, 255));
    private static readonly SolidColorBrush ClipTimeTextBrush = new(Color.FromArgb(215, 255, 255, 255));
    private static readonly SolidColorBrush ClipWhite245Brush = new(Color.FromArgb(245, 255, 255, 255));
    private static readonly SolidColorBrush ClipWhite240Brush = new(Color.FromArgb(240, 255, 255, 255));
    private static readonly SolidColorBrush ClipWhite200Brush = new(Color.FromArgb(200, 255, 255, 255));
    private static readonly SolidColorBrush ClipWhite165Brush = new(Color.FromArgb(165, 255, 255, 255));
    private static readonly SolidColorBrush ClipPinActiveBgBrush = new(Color.FromArgb(95, 250, 204, 21));
    private static readonly SolidColorBrush ClipPinInactiveBgBrush = new(Color.FromArgb(72, 0, 0, 0));
    private static readonly SolidColorBrush ClipPinActiveFgBrush = new(Color.FromArgb(255, 253, 224, 71));
    private static readonly SolidColorBrush ClipHeaderImageBgBrush = new(Color.FromArgb(255, 22, 62, 42));
    private static readonly SolidColorBrush ClipHeaderImageAccentBrush = new(Color.FromArgb(255, 52, 211, 153));
    private static readonly SolidColorBrush ClipHeaderFilesBgBrush = new(Color.FromArgb(255, 68, 48, 20));
    private static readonly SolidColorBrush ClipHeaderFilesAccentBrush = new(Color.FromArgb(255, 245, 158, 11));
    private static readonly SolidColorBrush ClipHeaderLinkBgBrush = new(Color.FromArgb(255, 24, 48, 86));
    private static readonly SolidColorBrush ClipHeaderLinkAccentBrush = new(Color.FromArgb(255, 96, 165, 250));
    private static readonly SolidColorBrush ClipHeaderSnippetBgBrush = new(Color.FromArgb(255, 58, 38, 92));
    private static readonly SolidColorBrush ClipHeaderSnippetAccentBrush = new(Color.FromArgb(255, 192, 132, 252));
    private static readonly SolidColorBrush ClipHeaderTextBgBrush = new(Color.FromArgb(255, 38, 42, 54));
    private static readonly SolidColorBrush ClipHeaderTextAccentBrush = new(Color.FromArgb(255, 203, 213, 225));
    private static readonly SolidColorBrush ClipMiniTileBorderBrush = new(Color.FromArgb(75, 0, 0, 0));
    private static readonly SolidColorBrush ClipMiniOrangeBrush = new(Color.FromArgb(255, 180, 118, 22));
    private static readonly SolidColorBrush ClipMiniPinkBrush = new(Color.FromArgb(255, 219, 39, 91));
    private static readonly SolidColorBrush ClipMiniTealBrush = new(Color.FromArgb(255, 15, 118, 110));
    private static readonly SolidColorBrush ClipMiniCrimsonBrush = new(Color.FromArgb(255, 225, 29, 72));
    private static readonly SolidColorBrush ClipMiniBlueBrush = new(Color.FromArgb(255, 37, 99, 235));
    private static readonly LinearGradientBrush ClipImageScrimBrush = new()
    {
        StartPoint = new Windows.Foundation.Point(0, 0),
        EndPoint = new Windows.Foundation.Point(0, 1),
        GradientStops =
        {
            new GradientStop { Color = Color.FromArgb(0, 0, 0, 0), Offset = 0 },
            new GradientStop { Color = Color.FromArgb(195, 10, 12, 16), Offset = 1 }
        }
    };
    private static readonly SolidColorBrush ClipPillActiveBgBrush = new(Color.FromArgb(86, 238, 242, 252));
    private static readonly SolidColorBrush ClipPillInactiveBgBrush = new(Color.FromArgb(24, 255, 255, 255));
    private static readonly SolidColorBrush ClipPillActiveBorderBrush = new(Color.FromArgb(128, 255, 255, 255));
    private static readonly SolidColorBrush ClipPillInactiveBorderBrush = ClipPillInactiveBgBrush;
    private static readonly SolidColorBrush ClipPillActiveFgBrush = new(Color.FromArgb(255, 255, 255, 255));
    private static readonly SolidColorBrush ClipPillInactiveFgBrush = new(Color.FromArgb(205, 255, 255, 255));

    private static readonly SolidColorBrush PrivacyMicActiveBrush = new(Color.FromArgb(255, 52, 211, 153));
    private static readonly SolidColorBrush PrivacyCamActiveBrush = new(Color.FromArgb(255, 251, 146, 60));
    private static readonly SolidColorBrush PrivacyScreenActiveBrush = new(Color.FromArgb(255, 244, 63, 94));
    private static readonly SolidColorBrush PrivacyIdleDotBrush = new(Color.FromArgb(100, 255, 255, 255));

    private void OnClipboardStoreChanged(object? sender, EventArgs e)
    {
        _dispatcher.TryEnqueue(() =>
        {
            _isClipboardUiDirty = true;
            UpdateHeaderBadgeText();
            if (_isExpanded && _activeTab == IslandTab.Clipboard)
            {
                RefreshClipboardListUi();
            }
        });
    }

    private void RefreshClipboardListUi()
    {
        var storeVersion = _clipboardStore.Version;
        if (!_isClipboardUiDirty &&
            _renderedClipboardVersion == storeVersion &&
            _renderedClipboardFilter == _clipboardFilter)
        {
            RefreshVisibleClipboardTimestampsOnly();
            return;
        }

        _isClipboardUiDirty = false;
        _renderedClipboardVersion = storeVersion;
        _renderedClipboardFilter = _clipboardFilter;

        var entries = _clipboardStore.Query(_clipboardFilter, 60);
        ClipboardEmptyPanel.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        _desiredClipboardIds.Clear();
        foreach (var entry in entries)
        {
            _desiredClipboardIds.Add(entry.Id);
        }

        if (_clipboardCardCache.Count > 0)
        {
            List<Guid>? staleIds = null;
            foreach (var id in _clipboardCardCache.Keys)
            {
                if (!_desiredClipboardIds.Contains(id))
                {
                    staleIds ??= new List<Guid>();
                    staleIds.Add(id);
                }
            }

            if (staleIds is not null)
            {
                foreach (var id in staleIds)
                {
                    if (_clipboardCardCache.Remove(id, out var removedSlot))
                    {
                        ClipboardItemsPanel.Children.Remove(removedSlot.CardButton);
                        DisposeClipboardCardSlot(removedSlot);
                    }
                }
            }
        }

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (!_clipboardCardCache.TryGetValue(entry.Id, out var slot))
            {
                slot = CreateClipboardCardSlot(entry);
                _clipboardCardCache[entry.Id] = slot;
            }
            else
            {
                UpdateClipboardCardSlot(slot, entry);
            }

            if (i >= ClipboardItemsPanel.Children.Count)
            {
                ClipboardItemsPanel.Children.Add(slot.CardButton);
            }
            else if (!ReferenceEquals(ClipboardItemsPanel.Children[i], slot.CardButton))
            {
                ClipboardItemsPanel.Children.Remove(slot.CardButton);
                if (i < ClipboardItemsPanel.Children.Count)
                {
                    ClipboardItemsPanel.Children.Insert(i, slot.CardButton);
                }
                else
                {
                    ClipboardItemsPanel.Children.Add(slot.CardButton);
                }
            }
        }

        while (ClipboardItemsPanel.Children.Count > entries.Count)
        {
            ClipboardItemsPanel.Children.RemoveAt(ClipboardItemsPanel.Children.Count - 1);
        }

        _dispatcher.TryEnqueue(UpdateClipboardScrollButtons);
    }

    private void RefreshVisibleClipboardTimestampsOnly()
    {
        foreach (var slot in _clipboardCardCache.Values)
        {
            var rel = FormatRelativeTime(slot.Entry.CreatedAt);
            if (!string.Equals(slot.LastTimeText, rel, StringComparison.Ordinal))
            {
                slot.LastTimeText = rel;
                slot.TimeText.Text = rel;
            }
        }
    }

    private static void DisposeClipboardCardSlot(ClipboardCardSlot slot)
    {
        slot.IsDisposed = true;
        if (slot.PreviewImage is not null)
        {
            slot.PreviewImage.Source = null;
        }
        try
        {
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(slot.CardGrid).Clip = null;
        }
        catch
        {
        }
    }

    private static (SolidColorBrush HeaderBrush, SolidColorBrush AccentBrush, string Glyph, string Title) ResolveClipboardCardTheme(ClipboardEntry entry)
    {
        var fileCount = entry.FilePaths?.Count ?? 0;
        var isMultiFiles = entry.Kind == ClipboardItemKind.Files && fileCount > 1;
        return entry.Kind switch
        {
            ClipboardItemKind.Image => (
                ClipHeaderImageBgBrush,
                ClipHeaderImageAccentBrush,
                "\uEB9F",
                "Image"),
            ClipboardItemKind.Files => (
                ClipHeaderFilesBgBrush,
                ClipHeaderFilesAccentBrush,
                isMultiFiles ? "\uE8F4" : "\uE8A5",
                isMultiFiles ? "Files" : "File"),
            ClipboardItemKind.Link => (
                ClipHeaderLinkBgBrush,
                ClipHeaderLinkAccentBrush,
                "\uE71B",
                "Link"),
            _ when entry.IsPinned => (
                ClipHeaderSnippetBgBrush,
                ClipHeaderSnippetAccentBrush,
                "\uE718",
                "Snippet"),
            _ => (
                ClipHeaderTextBgBrush,
                ClipHeaderTextAccentBrush,
                "\uE8C1",
                "Text")
        };
    }

    private ClipboardCardSlot CreateClipboardCardSlot(ClipboardEntry entry)
    {
        var fileCount = entry.FilePaths?.Count ?? 0;
        var isMultiFiles = entry.Kind == ClipboardItemKind.Files && fileCount > 1;
        var isSingleFile = entry.Kind == ClipboardItemKind.Files && fileCount <= 1;

        var (headerBrush, accentBrush, headerGlyph, headerTitle) = ResolveClipboardCardTheme(entry);

        var cardGrid = new Grid
        {
            Width = 126,
            Height = 148,
            Background = ClipCardBackgroundBrush
        };
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        ApplyRoundedClip(cardGrid, 126f, 148f, 15f);

        var headerBar = new Grid
        {
            Background = headerBrush,
            Padding = new Thickness(9, 0, 9, 0)
        };
        headerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var typeIcon = new FontIcon
        {
            FontFamily = IconsFontFamily,
            Glyph = headerGlyph,
            FontSize = 11,
            Foreground = accentBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0)
        };
        var typeText = new TextBlock
        {
            Text = headerTitle,
            FontFamily = _currentFontFamily,
            FontSize = ScaleTypographySize(11),
            FontWeight = FontWeights.SemiBold,
            Foreground = accentBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        var initialTimeText = FormatRelativeTime(entry.CreatedAt);
        var timeText = new TextBlock
        {
            Text = initialTimeText,
            FontFamily = _currentFontFamily,
            FontSize = ScaleTypographySize(10.5),
            FontWeight = FontWeights.Medium,
            Foreground = ClipTimeTextBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(typeIcon, 0);
        Grid.SetColumn(typeText, 1);
        Grid.SetColumn(timeText, 2);
        headerBar.Children.Add(typeIcon);
        headerBar.Children.Add(typeText);
        headerBar.Children.Add(timeText);
        Grid.SetRow(headerBar, 0);
        cardGrid.Children.Add(headerBar);

        var pinIcon = new FontIcon
        {
            FontFamily = IconsFontFamily,
            Glyph = "\uE718",
            FontSize = 9.5,
            Foreground = entry.IsPinned ? ClipPinActiveFgBrush : ClipWhite200Brush
        };
        var pinBtn = new Button
        {
            Width = 20,
            Height = 20,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Background = entry.IsPinned ? ClipPinActiveBgBrush : ClipPinInactiveBgBrush,
            BorderThickness = new Thickness(0),
            Content = pinIcon
        };

        var delBtn = new Button
        {
            Width = 20,
            Height = 20,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Background = ClipPinInactiveBgBrush,
            BorderThickness = new Thickness(0),
            Content = new FontIcon
            {
                FontFamily = IconsFontFamily,
                Glyph = "\uE74D",
                FontSize = 9.5,
                Foreground = ClipWhite200Brush
            }
        };

        var microActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center
        };
        microActions.Children.Add(pinBtn);
        microActions.Children.Add(delBtn);

        var bodyGrid = new Grid();
        Grid.SetRow(bodyGrid, 1);

        var typographyTargets = new List<(TextBlock TextBlock, double BaseFontSize)>(4)
        {
            (typeText, 11.0),
            (timeText, 10.5)
        };
        Image? previewImage = null;
        TextBlock? footerLabelBlock = null;
        string? lastFooterLabel = null;

        if (entry.Kind == ClipboardItemKind.Image && entry.ImagePngBytes is { Length: > 0 })
        {
            previewImage = new Image { Stretch = Stretch.UniformToFill };
            bodyGrid.Children.Add(previewImage);

            var scrim = new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                Height = 32,
                Padding = new Thickness(9, 0, 6, 6),
                Background = ClipImageScrimBrush
            };

            var footerRow = new Grid();
            footerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var resText = new TextBlock
            {
                Text = entry.ImageWidth > 0 && entry.ImageHeight > 0
                    ? $"{entry.ImageWidth} × {entry.ImageHeight}"
                    : (entry.SourceApp ?? "Image"),
                FontFamily = _currentFontFamily,
                FontSize = ScaleTypographySize(11),
                FontWeight = FontWeights.Medium,
                Foreground = ClipWhite240Brush,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            typographyTargets.Add((resText, 11.0));
            Grid.SetColumn(resText, 0);
            Grid.SetColumn(microActions, 1);
            footerRow.Children.Add(resText);
            footerRow.Children.Add(microActions);
            scrim.Child = footerRow;
            bodyGrid.Children.Add(scrim);
        }
        else
        {
            bodyGrid.Padding = new Thickness(10, 9, 10, 8);
            bodyGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            bodyGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var contentStack = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Top };

            if (isMultiFiles)
            {
                var cluster = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Height = 36, Margin = new Thickness(0, 0, 0, 2) };
                cluster.Children.Add(CreateMiniFileTile(32, ClipMiniOrangeBrush, "\uE8A5"));
                cluster.Children.Add(CreateMiniFileTile(16, ClipMiniPinkBrush, "\uE8A5"));
                cluster.Children.Add(CreateMiniFileTile(0, ClipMiniTealBrush, "\uEB9F"));
                contentStack.Children.Add(cluster);

                var firstPath = entry.FilePaths![0];
                var firstFileName = Path.GetFileName(firstPath);
                if (string.IsNullOrWhiteSpace(firstFileName)) firstFileName = firstPath;

                var titleStack = new StackPanel { Spacing = 1 };
                var countText = new TextBlock
                {
                    Text = $"{fileCount} files",
                    FontFamily = _currentFontFamily,
                    FontSize = ScaleTypographySize(12.5),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ClipWhite245Brush
                };
                var nameText = new TextBlock
                {
                    Text = firstFileName,
                    FontFamily = _currentFontFamily,
                    FontSize = ScaleTypographySize(11),
                    Foreground = ClipTimeTextBrush,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                typographyTargets.Add((countText, 12.5));
                typographyTargets.Add((nameText, 11.0));
                titleStack.Children.Add(countText);
                titleStack.Children.Add(nameText);
                contentStack.Children.Add(titleStack);
            }
            else if (isSingleFile)
            {
                contentStack.Children.Add(CreateMiniFileTile(0, ClipMiniCrimsonBrush, "\uE8A5", size: 36));
                var singlePath = entry.FilePaths?.FirstOrDefault() ?? entry.PreviewText;
                var fileName = Path.GetFileName(singlePath);
                if (string.IsNullOrWhiteSpace(fileName)) fileName = entry.PreviewText;

                var singleNameText = new TextBlock
                {
                    Text = fileName,
                    FontFamily = _currentFontFamily,
                    FontSize = ScaleTypographySize(12),
                    FontWeight = FontWeights.Medium,
                    Foreground = ClipWhite245Brush,
                    MaxLines = 2,
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                typographyTargets.Add((singleNameText, 12.0));
                contentStack.Children.Add(singleNameText);
            }
            else if (entry.Kind == ClipboardItemKind.Link)
            {
                contentStack.Children.Add(CreateMiniFileTile(0, ClipMiniBlueBrush, "\uE71B", size: 32));
                var linkText = new TextBlock
                {
                    Text = entry.PreviewText,
                    FontFamily = _currentFontFamily,
                    FontSize = ScaleTypographySize(11.5),
                    FontWeight = FontWeights.Medium,
                    Foreground = ClipWhite245Brush,
                    MaxLines = 3,
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                typographyTargets.Add((linkText, 11.5));
                contentStack.Children.Add(linkText);
            }
            else
            {
                var bodyText = new TextBlock
                {
                    Text = entry.PreviewText,
                    FontFamily = _currentFontFamily,
                    FontSize = ScaleTypographySize(11.5),
                    FontWeight = FontWeights.Medium,
                    Foreground = ClipWhite245Brush,
                    MaxLines = 4,
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                typographyTargets.Add((bodyText, 11.5));
                contentStack.Children.Add(bodyText);
            }

            Grid.SetRow(contentStack, 0);
            bodyGrid.Children.Add(contentStack);

            lastFooterLabel = ResolveClipboardFooterLabel(entry);
            var footerRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            footerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            footerLabelBlock = new TextBlock
            {
                Text = lastFooterLabel,
                FontFamily = _currentFontFamily,
                FontSize = ScaleTypographySize(10.5),
                Foreground = ClipWhite165Brush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            typographyTargets.Add((footerLabelBlock, 10.5));
            Grid.SetColumn(footerLabelBlock, 0);
            Grid.SetColumn(microActions, 1);
            footerRow.Children.Add(footerLabelBlock);
            footerRow.Children.Add(microActions);
            Grid.SetRow(footerRow, 1);
            bodyGrid.Children.Add(footerRow);
        }

        cardGrid.Children.Add(bodyGrid);

        var cardBtn = new Button
        {
            Content = cardGrid,
            Width = 126,
            Height = 148,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(15),
            Background = ClipTransparentBrush,
            BorderBrush = ClipCardBorderBrush,
            BorderThickness = new Thickness(1)
        };

        var slot = new ClipboardCardSlot(
            entry,
            cardBtn,
            cardGrid,
            headerBar,
            typeIcon,
            typeText,
            timeText,
            pinBtn,
            pinIcon,
            previewImage,
            footerLabelBlock,
            typographyTargets,
            initialTimeText,
            lastFooterLabel);

        pinBtn.Click += (_, _) => _clipboardStore.TogglePin(slot.Entry.Id);
        delBtn.Click += (_, _) => _clipboardStore.Delete(slot.Entry.Id);
        cardBtn.Click += async (_, _) =>
        {
            try
            {
                if (await _clipboardMonitor.CopyEntryToClipboardAsync(slot.Entry))
                {
                    ShowToast("Copied from history");
                }
            }
            catch
            {
            }
        };

        if (previewImage is not null && entry.ImagePngBytes is { Length: > 0 })
        {
            _ = LoadClipboardThumbnailAsync(slot, entry.ContentHash, entry.ImagePngBytes);
        }

        return slot;
    }

    private void UpdateClipboardCardSlot(ClipboardCardSlot slot, ClipboardEntry entry)
    {
        var wasPinned = slot.Entry.IsPinned;
        slot.Entry = entry;

        if (wasPinned != entry.IsPinned)
        {
            var (headerBrush, accentBrush, headerGlyph, headerTitle) = ResolveClipboardCardTheme(entry);
            slot.HeaderBar.Background = headerBrush;
            slot.TypeIcon.Glyph = headerGlyph;
            slot.TypeIcon.Foreground = accentBrush;
            slot.TypeText.Text = headerTitle;
            slot.TypeText.Foreground = accentBrush;
            slot.PinButton.Background = entry.IsPinned ? ClipPinActiveBgBrush : ClipPinInactiveBgBrush;
            slot.PinIcon.Foreground = entry.IsPinned ? ClipPinActiveFgBrush : ClipWhite200Brush;

            if (slot.FooterLabelBlock is not null)
            {
                var nextFooter = ResolveClipboardFooterLabel(entry);
                if (!string.Equals(slot.LastFooterLabel, nextFooter, StringComparison.Ordinal))
                {
                    slot.LastFooterLabel = nextFooter;
                    slot.FooterLabelBlock.Text = nextFooter;
                }
            }
        }

        var rel = FormatRelativeTime(entry.CreatedAt);
        if (!string.Equals(slot.LastTimeText, rel, StringComparison.Ordinal))
        {
            slot.LastTimeText = rel;
            slot.TimeText.Text = rel;
        }
    }

    private void ApplyTypographyToClipboardCard(ClipboardCardSlot slot)
    {
        foreach (var (tb, baseSize) in slot.TypographyTargets)
        {
            tb.FontFamily = _currentFontFamily;
            tb.FontSize = ScaleTypographySize(baseSize);
        }
    }

    private async Task LoadClipboardThumbnailAsync(ClipboardCardSlot slot, string contentHash, byte[] pngBytes)
    {
        if (slot.IsDisposed || slot.PreviewImage is null)
        {
            return;
        }

        var cacheKey = !string.IsNullOrEmpty(contentHash)
            ? contentHash
            : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pngBytes));

        if (_clipboardThumbnailCache.TryGetValue(cacheKey, out var cachedBitmap))
        {
            slot.PreviewImage.Source = cachedBitmap;
            return;
        }

        var bmp = await DecodeBitmapImageAsync(pngBytes, decodePixelWidth: 140);
        if (bmp is null)
        {
            return;
        }

        if (!_clipboardThumbnailCache.ContainsKey(cacheKey))
        {
            if (_clipboardThumbnailCache.Count >= 64)
            {
                while (_clipboardThumbnailLru.Count > 0 && _clipboardThumbnailCache.Count >= 64)
                {
                    var oldestKey = _clipboardThumbnailLru.Dequeue();
                    _clipboardThumbnailCache.Remove(oldestKey);
                }
            }
            _clipboardThumbnailCache[cacheKey] = bmp;
            _clipboardThumbnailLru.Enqueue(cacheKey);
        }

        if (!slot.IsDisposed && slot.PreviewImage is not null)
        {
            slot.PreviewImage.Source = _clipboardThumbnailCache[cacheKey];
        }
    }

    private static Border CreateMiniFileTile(double leftMargin, Brush fill, string glyph, double size = 34) =>
        new()
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(9),
            Margin = new Thickness(leftMargin, 0, 0, 0),
            Background = fill,
            BorderBrush = ClipMiniTileBorderBrush,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon
            {
                FontFamily = IconsFontFamily,
                Glyph = glyph,
                FontSize = size * 0.44,
                Foreground = ClipWhite245Brush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

    private static string ResolveClipboardFooterLabel(ClipboardEntry entry)
    {
        if (entry.Kind == ClipboardItemKind.Files && entry.FilePaths is { Count: > 0 } filePaths)
        {
            var dir = Path.GetDirectoryName(filePaths[0]);
            var folder = string.IsNullOrWhiteSpace(dir) ? string.Empty : Path.GetFileName(dir);
            if (!string.IsNullOrWhiteSpace(folder))
            {
                return folder;
            }
        }

        if (!string.IsNullOrWhiteSpace(entry.SourceApp))
        {
            return entry.SourceApp;
        }

        return entry.IsPinned ? "Snippet" : "Clipboard";
    }

    private void UpdateClipboardScrollButtons()
    {
        var maxScroll = ClipboardScrollViewer.ScrollableWidth;
        var offset = ClipboardScrollViewer.HorizontalOffset;
        ClipboardScrollLeftButton.Visibility = maxScroll > 2 && offset > 2
            ? Visibility.Visible
            : Visibility.Collapsed;
        ClipboardScrollRightButton.Visibility = maxScroll > 2 && offset < maxScroll - 2
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void ClipboardScrollViewer_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) =>
        UpdateClipboardScrollButtons();

    private void ClipboardScrollViewer_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (ClipboardScrollViewer.ScrollableWidth <= 1)
        {
            return;
        }

        var delta = e.GetCurrentPoint(ClipboardScrollViewer).Properties.MouseWheelDelta;
        var target = Math.Clamp(ClipboardScrollViewer.HorizontalOffset - (delta * 0.8), 0, ClipboardScrollViewer.ScrollableWidth);
        ClipboardScrollViewer.ChangeView(target, null, null, disableAnimation: false);
        e.Handled = true;
    }

    private void ClipboardScrollLeftButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Math.Max(0, ClipboardScrollViewer.HorizontalOffset - 136);
        ClipboardScrollViewer.ChangeView(target, null, null, disableAnimation: false);
    }

    private void ClipboardScrollRightButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Math.Min(ClipboardScrollViewer.ScrollableWidth, ClipboardScrollViewer.HorizontalOffset + 136);
        ClipboardScrollViewer.ChangeView(target, null, null, disableAnimation: false);
    }

    private void ClipboardFilterButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string tag)
        {
            return;
        }

        _clipboardFilter = tag switch
        {
            "Text" => ClipboardFilterTab.Text,
            "Links" => ClipboardFilterTab.Links,
            "Images" => ClipboardFilterTab.Images,
            "Files" => ClipboardFilterTab.Files,
            "Pinned" => ClipboardFilterTab.Pinned,
            _ => ClipboardFilterTab.All
        };

        UpdateClipboardFilterButtons();
        RefreshClipboardListUi();
        ClipboardScrollViewer.ChangeView(0, null, null, disableAnimation: true);
    }

    private void UpdateClipboardFilterButtons()
    {
        ApplyClipboardPillStyle(ClipFilterAll, _clipboardFilter == ClipboardFilterTab.All);
        ApplyClipboardPillStyle(ClipFilterText, _clipboardFilter == ClipboardFilterTab.Text);
        ApplyClipboardPillStyle(ClipFilterLinks, _clipboardFilter == ClipboardFilterTab.Links);
        ApplyClipboardPillStyle(ClipFilterImages, _clipboardFilter == ClipboardFilterTab.Images);
        ApplyClipboardPillStyle(ClipFilterFiles, _clipboardFilter == ClipboardFilterTab.Files);
        ApplyClipboardPillStyle(ClipFilterPinned, _clipboardFilter == ClipboardFilterTab.Pinned);
    }

    private static void ApplyClipboardPillStyle(Button button, bool active)
    {
        button.Background = active ? ClipPillActiveBgBrush : ClipPillInactiveBgBrush;
        button.BorderBrush = active ? ClipPillActiveBorderBrush : ClipPillInactiveBorderBrush;
        button.BorderThickness = new Thickness(1);
        button.Foreground = active ? ClipPillActiveFgBrush : ClipPillInactiveFgBrush;
        button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void ClipboardClearButton_Click(object sender, RoutedEventArgs e)
    {
        var removed = _clipboardStore.ClearUnpinned();
        if (removed > 0)
        {
            ShowToast($"Cleared {removed} item(s)");
        }
    }

    // ===================== SYSTEM FLYOUTS, AUDIO, BRIGHTNESS, BATTERY & PRIVACY =====================

    private void OnSpeakerVolumeChanged(object? sender, (int Percent, bool IsMuted, bool FromExternal) e)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_settingsService.Current.SuppressNativeVolumeFlyout)
            {
                _overlaySuppressor.ScanAndSuppressVisibleOverlays();
            }
            UpdateSpeakerUi(e.Percent, e.IsMuted);
            if (e.FromExternal && _settingsService.Current.ShowSystemFlyouts && !_isExpanded)
            {
                ShowSystemFlyout(
                    FlyoutKind.Volume,
                    e.IsMuted ? "Volume Muted" : "Volume",
                    e.IsMuted ? "Muted" : $"{e.Percent}%",
                    e.IsMuted ? 0 : e.Percent,
                    e.IsMuted ? "\uE74F" : "\uE767",
                    e.IsMuted ? Color.FromArgb(255, 248, 113, 113) : Color.FromArgb(255, 96, 165, 250));
            }
        });
    }

    private void OnExternalBrightnessChanged(object? sender, int percent)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_settingsService.Current.SuppressNativeVolumeFlyout)
            {
                _overlaySuppressor.ScanAndSuppressVisibleOverlays();
            }
            UpdateBrightnessUi(percent, _brightnessService.IsSupported);
            if (_settingsService.Current.ShowSystemFlyouts && !_isExpanded)
            {
                ShowSystemFlyout(
                    FlyoutKind.Brightness,
                    "Brightness",
                    $"{percent}%",
                    percent,
                    "\uE706",
                    Color.FromArgb(255, 251, 191, 36));
            }
        });
    }

    private void OnBatteryStatusChanged(object? sender, (BatteryStatusInfo Status, string? FlyoutMessage) e)
    {
        _dispatcher.TryEnqueue(() =>
        {
            ApplyBatteryUi(e.Status);
            if (!string.IsNullOrWhiteSpace(e.FlyoutMessage) &&
                _settingsService.Current.ShowSystemFlyouts &&
                !_isExpanded)
            {
                var accent = e.Status.ChargePercent <= 20 && !e.Status.IsPluggedIn
                    ? Color.FromArgb(255, 248, 113, 113)
                    : Color.FromArgb(255, 52, 211, 153);
                ShowSystemFlyout(
                    FlyoutKind.Battery,
                    e.FlyoutMessage,
                    $"{e.Status.ChargePercent}%",
                    e.Status.ChargePercent,
                    e.Status.IsCharging ? "\uEBB5" : "\uE83F",
                    accent);
            }
        });
    }

    private void OnMicMuteChanged(object? sender, bool isMuted)
    {
        _dispatcher.TryEnqueue(() =>
        {
            var (pct, _, _) = _coreAudioService.GetMicState();
            UpdateMicUi(pct, isMuted);
        });
    }

    private void OnPrivacyStatusChanged(object? sender, PrivacyStatusInfo status)
    {
        _dispatcher.TryEnqueue(() =>
        {
            _privacyStatus = status;
            ApplyPrivacyUi(status);
            EvaluateAutoVisibility();
        });
    }

    private void CheckClipboardForExternalScreenshot(bool printScreenPressed)
    {
        try
        {
            var hasImage = Win32Native.IsClipboardFormatAvailable(Win32Native.CF_BITMAP) ||
                           Win32Native.IsClipboardFormatAvailable(Win32Native.CF_DIB) ||
                           Win32Native.IsClipboardFormatAvailable(Win32Native.CF_DIBV5);
            if (!hasImage)
            {
                return;
            }

            var ownerProc = GetWindowProcessName(Win32Native.GetClipboardOwner());
            if (ownerProc.Equals("DynamicNotifier", StringComparison.OrdinalIgnoreCase) ||
                ownerProc.Equals("NotchIsland", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (PrivacyStatusFormatter.IsScreenshotToolProcess(ownerProc))
            {
                _privacyService.RecordScreenActivity(PrivacyStatusFormatter.FormatFriendlyAppName(ownerProc));
                _privacyService.Refresh();
            }
            else if (printScreenPressed)
            {
                _privacyService.RecordScreenActivity("Windows Screenshot");
                _privacyService.Refresh();
            }
        }
        catch
        {
        }
    }

    private static string GetWindowProcessName(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return string.Empty;
        }

        try
        {
            Win32Native.GetWindowThreadProcessId(hwnd, out var pid);
            return Win32Native.TryGetProcessNameById(pid);
        }
        catch
        {
            return string.Empty;
        }
    }

    private async Task InitializeQuickControlsAsync()
    {
        try
        {
            await _quickControls.InitializeAsync();
        }
        catch
        {
        }
    }

    private void OnQuickControlsStateChanged(object? sender, EventArgs e)
    {
        _dispatcher.TryEnqueue(UpdateQuickControlsTilesUi);
    }

    private static void ApplyRoundedClip(FrameworkElement element, float width, float height, float radius)
    {
        try
        {
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;
            var geom = compositor.CreateRoundedRectangleGeometry();
            geom.Size = new System.Numerics.Vector2(width, height);
            geom.CornerRadius = new System.Numerics.Vector2(radius, radius);
            visual.Clip = compositor.CreateGeometricClip(geom);
        }
        catch
        {
        }
    }

    private static double GetControlsTabHeightDip(IslandSettings settings) =>
        settings.ShowQuickControlsPowerModes
            ? ExpandedControlsHeightDip
            : ExpandedControlsNoPowerHeightDip;

    private double ComputeExpandedContentWidthDip()
    {
        var fontExtra = Math.Max(0.0, _currentFontScale - 1.0);
        var baseW = Math.Ceiling(ExpandedWidthDip * (1.0 + fontExtra * 0.45));
        if (ExpandedView.Visibility == Visibility.Visible &&
            _activeTab == IslandTab.Clipboard &&
            ClipboardTabContent.Visibility == Visibility.Visible)
        {
            if (double.IsNaN(_cachedClipboardHeaderWidthDip))
            {
                ClipboardHeaderRow.Measure(new Windows.Foundation.Size(900, 160));
                if (ClipboardHeaderRow.DesiredSize.Width > 1)
                {
                    _cachedClipboardHeaderWidthDip = Math.Ceiling(ClipboardHeaderRow.DesiredSize.Width) + 34.0;
                }
            }
            if (!double.IsNaN(_cachedClipboardHeaderWidthDip))
            {
                baseW = Math.Max(baseW, _cachedClipboardHeaderWidthDip);
            }
        }
        return baseW;
    }

    private double MeasureQuickTilesMinimumHeight(double availableTileGridWidth)
    {
        var colW = Math.Max(68.0, (availableTileGridWidth - 14.0) / 3.0);
        Button[] tiles =
        {
            WifiTileButton,
            BluetoothTileButton,
            NightLightTileButton,
            FocusTileButton,
            MuteTileButton,
            PowerOrWallpaperTileButton
        };

        var maxTileH = 0.0;
        if (ExpandedView.Visibility == Visibility.Visible && ControlsTabContent.Visibility == Visibility.Visible)
        {
            foreach (var tile in tiles)
            {
                tile.Measure(new Windows.Foundation.Size(colW, 400));
                maxTileH = Math.Max(maxTileH, tile.DesiredSize.Height);
            }
        }

        if (maxTileH <= 1.0)
        {
            maxTileH = Math.Max(65.0, 36.0 + ScaleTypographySize(11.0) * 1.45 + ScaleTypographySize(10.0) * 1.45);
        }

        return Math.Ceiling(maxTileH) * 2.0 + 7.0;
    }

    private void ApplyQuickControlsLayout(IslandSettings settings)
    {
        var showBrightness = settings.ShowQuickControlsBrightness;
        var showPower = settings.ShowQuickControlsPowerModes;
        var baseCapsuleH = showPower ? QuickCapsuleDefaultHeightDip : QuickCapsuleExpandedHeightDip;
        var volumeW = showBrightness ? QuickCapsulePairWidthDip : QuickCapsuleSoloVolumeWidthDip;
        var sliderReserve = showBrightness ? QuickCapsulePairWidthDip * 2.0 + 8.0 + 10.0 : volumeW + 10.0;
        var availTileGridW = Math.Max(200.0, ComputeExpandedContentWidthDip() - 32.0 - sliderReserve);
        var minTilesH = MeasureQuickTilesMinimumHeight(availTileGridW);
        var capsuleH = Math.Max(baseCapsuleH, minTilesH);

        _quickTileGridMinHeightDip = capsuleH;
        _quickCapsuleHeightDip = capsuleH;

        BrightnessCapsule.Visibility = showBrightness ? Visibility.Visible : Visibility.Collapsed;
        BrightnessCapsule.Width = QuickCapsulePairWidthDip;
        BrightnessCapsule.Height = capsuleH;

        VolumeCapsule.Width = volumeW;
        VolumeCapsule.Height = capsuleH;
        QuickTilesGrid.MinHeight = capsuleH;
        PowerModeControlBorder.Visibility = showPower ? Visibility.Visible : Visibility.Collapsed;

        ApplyRoundedClip(BrightnessCapsule, (float)QuickCapsulePairWidthDip, (float)capsuleH, 18f);
        ApplyRoundedClip(VolumeCapsule, (float)volumeW, (float)capsuleH, 18f);

        UpdateBrightnessUi(_currentBrightnessPct, _brightnessSupported);
        UpdateSpeakerUi(_currentSpeakerPct, _currentSpeakerMuted);
    }

    private void UpdateSpeakerUi(int percent, bool isMuted)
    {
        _isUpdatingControlsUi = true;
        try
        {
            _currentSpeakerPct = Math.Clamp(percent, 0, 100);
            _currentSpeakerMuted = isMuted;
            var capsuleHeight = _quickCapsuleHeightDip > 1 ? _quickCapsuleHeightDip : QuickCapsuleDefaultHeightDip;
            var effectivePct = isMuted ? 0 : _currentSpeakerPct;
            VolumeFillBar.Height = Math.Clamp(effectivePct / 100.0 * capsuleHeight, 0, capsuleHeight);

            var darkInk = new SolidColorBrush(Color.FromArgb(255, 20, 22, 29));
            var lightInk = new SolidColorBrush(Color.FromArgb(242, 255, 255, 255));

            VolumeControlPercentText.Text = isMuted ? "Muted" : $"{percent}%";
            VolumeControlPercentText.Foreground = effectivePct >= 82 ? darkInk : lightInk;
            SpeakerGlyph.Glyph = (isMuted || percent == 0) ? "\uE74F" : "\uE767";
            SpeakerGlyph.Foreground = effectivePct >= 18 ? darkInk : lightInk;

            const double mediaTrackWidth = 116.0;
            MediaVolumeFillBar.Width = Math.Clamp(effectivePct / 100.0 * mediaTrackWidth, 0, mediaTrackWidth);
            MediaVolumeGlyph.Glyph = (isMuted || percent == 0) ? "\uE74F" : "\uE767";

            // Update Mute quick tile in Control Center grid
            MuteTileButton.Background = isMuted
                ? new SolidColorBrush(Color.FromArgb(68, 244, 63, 94))
                : CreateInactiveControlTileBrush();
            MuteIconCircle.Background = isMuted
                ? new SolidColorBrush(Color.FromArgb(255, 244, 63, 94))
                : CreateInactiveControlCircleBrush();
            MuteTileGlyph.Glyph = isMuted ? "\uE74F" : "\uE767";
            MuteTileStateText.Text = isMuted ? "Muted" : "Sound on";
            MuteTileStateText.Foreground = new SolidColorBrush(Color.FromArgb(isMuted ? (byte)228 : (byte)190, 255, 255, 255));
        }
        finally
        {
            _isUpdatingControlsUi = false;
        }
    }

    private void UpdateBrightnessUi(int percent, bool supported)
    {
        _isUpdatingControlsUi = true;
        try
        {
            _currentBrightnessPct = Math.Clamp(percent, 0, 100);
            _brightnessSupported = supported;

            var capsuleHeight = _quickCapsuleHeightDip > 1 ? _quickCapsuleHeightDip : QuickCapsuleDefaultHeightDip;
            var effectivePct = supported ? _currentBrightnessPct : 100;
            BrightnessFillBar.Height = supported
                ? Math.Clamp(effectivePct / 100.0 * capsuleHeight, 0, capsuleHeight)
                : 0;

            var darkInk = new SolidColorBrush(Color.FromArgb(255, 20, 22, 29));
            var lightInk = new SolidColorBrush(Color.FromArgb(242, 255, 255, 255));

            BrightnessControlPercentText.Text = supported ? $"{_currentBrightnessPct}%" : "N/A";
            BrightnessControlPercentText.Foreground = (supported && effectivePct >= 82) ? darkInk : lightInk;
            BrightnessCapsuleGlyph.Foreground = (supported && effectivePct >= 18) ? darkInk : lightInk;
        }
        finally
        {
            _isUpdatingControlsUi = false;
        }
    }

    private void UpdateMicUi(int percent, bool isMuted)
    {
        _isUpdatingControlsUi = true;
        try
        {
            MicLevelSlider.Value = percent;
            MicLevelPercentText.Text = $"{percent}%";
            GlobalMicGlyph.Glyph = isMuted ? "\uEC54" : "\uE720";
            GlobalMicStateText.Text = isMuted ? "Mic Muted" : "Mic Live";
            GlobalMicMuteButton.Background = isMuted
                ? new SolidColorBrush(Color.FromArgb(200, 220, 38, 38))
                : new SolidColorBrush(Color.FromArgb(72, 16, 185, 129));
        }
        finally
        {
            _isUpdatingControlsUi = false;
        }
    }

    private void ApplyBatteryUi(BatteryStatusInfo battery)
    {
        _hasSystemBattery = battery.HasBattery;
        _lastBattery = battery;
        UpdateQuickControlsTilesUi();
    }

    private static SolidColorBrush CreateInactiveControlTileBrush() =>
        new(Color.FromArgb(46, 12, 16, 26));

    private static SolidColorBrush CreateInactiveControlCircleBrush() =>
        new(Color.FromArgb(72, 20, 26, 40));

    private void UpdateQuickControlsTilesUi()
    {
        var settings = _settingsService.Current;

        // Wi-Fi tile
        var wifiOn = _quickControls.IsWifiOn || !_enableSystemIntegration;
        WifiTileButton.Background = wifiOn
            ? new SolidColorBrush(Color.FromArgb(64, 24, 52, 92))
            : CreateInactiveControlTileBrush();
        WifiIconCircle.Background = wifiOn
            ? new SolidColorBrush(Color.FromArgb(255, 10, 132, 255))
            : CreateInactiveControlCircleBrush();
        WifiTileStateText.Text = !_enableSystemIntegration
            ? "On"
            : (_quickControls.HasWifi ? (_quickControls.IsWifiOn ? "On" : "Off") : "Unavailable");

        // Bluetooth tile
        var btOn = _quickControls.IsBluetoothOn || !_enableSystemIntegration;
        BluetoothTileButton.Background = btOn
            ? new SolidColorBrush(Color.FromArgb(64, 24, 52, 92))
            : CreateInactiveControlTileBrush();
        BluetoothIconCircle.Background = btOn
            ? new SolidColorBrush(Color.FromArgb(255, 10, 132, 255))
            : CreateInactiveControlCircleBrush();
        BluetoothTileStateText.Text = !_enableSystemIntegration
            ? "On"
            : (_quickControls.HasBluetooth ? (_quickControls.IsBluetoothOn ? "On" : "Off") : "Unavailable");

        // Night light tile
        var nlOn = _quickControls.IsNightLightOn;
        NightLightTileButton.Background = nlOn
            ? new SolidColorBrush(Color.FromArgb(68, 120, 65, 18))
            : CreateInactiveControlTileBrush();
        NightLightIconCircle.Background = nlOn
            ? new SolidColorBrush(Color.FromArgb(255, 245, 158, 11))
            : CreateInactiveControlCircleBrush();
        NightLightTileStateText.Text = nlOn ? "On" : "Off";

        // Focus / Quiet notifications tile
        var focusOn = !settings.ShowSystemNotifications;
        FocusTileButton.Background = focusOn
            ? new SolidColorBrush(Color.FromArgb(68, 76, 48, 120))
            : CreateInactiveControlTileBrush();
        FocusIconCircle.Background = focusOn
            ? new SolidColorBrush(Color.FromArgb(255, 139, 92, 246))
            : CreateInactiveControlCircleBrush();
        FocusTileStateText.Text = focusOn ? "On" : "Off";

        // 6th Tile: Laptop shows Battery %, Desktop shows Live Wallpaper toggle (never "AC Power · Desktop")
        if (_hasSystemBattery)
        {
            var isLow = _lastBattery.ChargePercent <= 20 && !_lastBattery.IsPluggedIn;
            var accent = isLow ? Color.FromArgb(255, 239, 68, 68) : Color.FromArgb(255, 22, 163, 74);
            PowerOrWallpaperTileButton.Background = new SolidColorBrush(Color.FromArgb(52, accent.R, accent.G, accent.B));
            PowerOrWallpaperIconCircle.Background = new SolidColorBrush(accent);
            PowerOrWallpaperGlyph.Glyph = _lastBattery.IsCharging ? "\uEBB5" : "\uE83F";
            PowerOrWallpaperTitleText.Text = $"{_lastBattery.ChargePercent}%";
            PowerOrWallpaperStateText.Text = _lastBattery.IsCharging
                ? "Charging"
                : (_lastBattery.IsPluggedIn ? "Plugged in" : "Battery");
        }
        else
        {
            var wpActive = settings.EnableVideoWallpaper && !string.IsNullOrWhiteSpace(settings.VideoWallpaperPath);
            PowerOrWallpaperTileButton.Background = wpActive
                ? new SolidColorBrush(Color.FromArgb(56, 16, 185, 129))
                : CreateInactiveControlTileBrush();
            PowerOrWallpaperIconCircle.Background = wpActive
                ? new SolidColorBrush(Color.FromArgb(255, 16, 185, 129))
                : CreateInactiveControlCircleBrush();
            PowerOrWallpaperGlyph.Glyph = "\uE786";
            PowerOrWallpaperTitleText.Text = "Wallpaper";
            PowerOrWallpaperStateText.Text = wpActive ? "Live" : "Off";
        }

        // Bottom Power Mode segmented control
        ApplyPowerSegmentVisual(PowerBatteryButton, PowerBatteryText, _quickControls.ActivePowerPreset == PowerProfilePreset.Battery);
        ApplyPowerSegmentVisual(PowerBalancedButton, PowerBalancedText, _quickControls.ActivePowerPreset == PowerProfilePreset.Balanced);
        ApplyPowerSegmentVisual(PowerPerformanceButton, PowerPerformanceText, _quickControls.ActivePowerPreset == PowerProfilePreset.Performance);
    }

    private static void ApplyPowerSegmentVisual(Button btn, TextBlock text, bool active)
    {
        btn.Background = active
            ? new SolidColorBrush(Color.FromArgb(92, 28, 36, 54))
            : new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        btn.BorderBrush = active
            ? new SolidColorBrush(Color.FromArgb(115, 255, 255, 255))
            : new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        btn.BorderThickness = new Thickness(1);
        text.Foreground = active
            ? new SolidColorBrush(Color.FromArgb(255, 255, 255, 255))
            : new SolidColorBrush(Color.FromArgb(204, 255, 255, 255));
        text.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
    }

    private void ApplyPrivacyUi(PrivacyStatusInfo status)
    {
        var showDots = _settingsService.Current.ShowPrivacyDots;
        var hasActivePrivacy = showDots && status.AnyActive;
        var idlePillLabel = hasActivePrivacy ? PrivacyStatusFormatter.FormatCompactPillLabel(status) : string.Empty;
        var mediaPillLabel = hasActivePrivacy ? PrivacyStatusFormatter.FormatMediaPillLabel(status) : string.Empty;
        var detailedTooltip = PrivacyStatusFormatter.FormatDetailedTooltip(status);

        IdleMicDot.Visibility = showDots && status.IsMicInUse ? Visibility.Visible : Visibility.Collapsed;
        IdleCamDot.Visibility = showDots && status.IsCameraInUse ? Visibility.Visible : Visibility.Collapsed;
        IdleScreenDot.Visibility = showDots && status.IsScreenCaptureInUse ? Visibility.Visible : Visibility.Collapsed;
        IdlePrivacySourceText.Text = idlePillLabel;
        IdlePrivacySourcePill.Visibility = !string.IsNullOrWhiteSpace(idlePillLabel)
            ? Visibility.Visible
            : Visibility.Collapsed;
        IdlePrivacyDotsPanel.Visibility = hasActivePrivacy ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(IdlePrivacyDotsPanel, detailedTooltip);

        if (IdlePrivacySourcePill.Visibility == Visibility.Visible)
        {
            IdlePrivacySourcePill.Measure(new Windows.Foundation.Size(260, 60));
            _measuredIdlePrivacyWidth = IdlePrivacySourcePill.DesiredSize.Width;
        }
        else
        {
            _measuredIdlePrivacyWidth = 0;
        }

        MediaMicDot.Visibility = IdleMicDot.Visibility;
        MediaCamDot.Visibility = IdleCamDot.Visibility;
        MediaScreenDot.Visibility = IdleScreenDot.Visibility;
        MediaPrivacySourceText.Text = mediaPillLabel;
        var showMediaPill = IsMediaActive && !_isToastVisible && !string.IsNullOrWhiteSpace(mediaPillLabel);
        MediaPrivacySourcePill.Visibility = showMediaPill
            ? Visibility.Visible
            : Visibility.Collapsed;
        MediaPrivacyDotsPanel.Visibility = hasActivePrivacy &&
                                           (IsMediaActive || _isToastVisible) &&
                                           !_activeFlyoutKind.HasValue &&
                                           _activeNotification is null
            ? Visibility.Visible
            : Visibility.Collapsed;
        ToolTipService.SetToolTip(MediaPrivacyDotsPanel, detailedTooltip);

        if (MediaPrivacySourcePill.Visibility == Visibility.Visible)
        {
            MediaPrivacySourcePill.Measure(new Windows.Foundation.Size(160, 60));
            _measuredMediaPrivacyWidth = MediaPrivacySourcePill.DesiredSize.Width;
        }
        else
        {
            _measuredMediaPrivacyWidth = 0;
        }

        TabCallsActiveDot.Visibility = status.AnyActive ? Visibility.Visible : Visibility.Collapsed;

        // Calls tab details
        if (status.IsMicInUse)
        {
            CallTimerText.Text = $"On Call · {FormatTime(status.CallDuration)}";
        }
        else
        {
            CallTimerText.Text = "Idle · No active call";
        }

        var allApps = status.MicApps
            .Concat(status.CameraApps)
            .Concat(status.ScreenApps)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        PrivacyAppsSummaryText.Text = allApps.Count > 0
            ? $"Active: {string.Join(", ", allApps)}"
            : "No app accessing microphone, camera, or screen";

        MicBadgeDot.Fill = status.IsMicInUse ? PrivacyMicActiveBrush : PrivacyIdleDotBrush;
        MicBadgeText.Text = status.IsMicInUse ? $"Mic: {string.Join(", ", status.MicApps)}" : "Mic: Idle";
        SetToolTipIfChanged(MicPrivacyBadge, ref _lastMicBadgeTooltip, status.IsMicInUse ? $"Microphone: {string.Join(", ", status.MicApps)}" : "Microphone: Idle");

        CamBadgeDot.Fill = status.IsCameraInUse ? PrivacyCamActiveBrush : PrivacyIdleDotBrush;
        CamBadgeText.Text = status.IsCameraInUse ? $"Cam: {string.Join(", ", status.CameraApps)}" : "Cam: Idle";
        SetToolTipIfChanged(CamPrivacyBadge, ref _lastCamBadgeTooltip, status.IsCameraInUse ? $"Camera: {string.Join(", ", status.CameraApps)}" : "Camera: Idle");

        ScreenBadgeDot.Fill = status.IsScreenCaptureInUse ? PrivacyScreenActiveBrush : PrivacyIdleDotBrush;
        ScreenBadgeText.Text = status.IsScreenCaptureInUse ? $"Screen: {string.Join(", ", status.ScreenApps)}" : "Screen: Idle";
        SetToolTipIfChanged(ScreenPrivacyBadge, ref _lastScreenBadgeTooltip, status.IsScreenCaptureInUse ? $"Screen: {string.Join(", ", status.ScreenApps)}" : "Screen: Idle");

        UpdateHeaderBadgeText();

        if (!_isExpanded && _activeFlyoutKind is null && !_isToastVisible && _activeNotification is null)
        {
            UpdateTargetGeometry(animate: true);
        }
    }

    private void OnExternalNotificationOverlayDetected(object? sender, IntPtr hwnd)
    {
        if (!_enableSystemIntegration || !_settingsService.Current.RedirectExternalNotificationPopups)
        {
            return;
        }

        _externalNotificationService.NotifyOverlayDetected(hwnd);
    }

    private void OnNotificationDatabaseActivity(object? sender, EventArgs e)
    {
        if (!_enableSystemIntegration || !_settingsService.Current.SuppressDefaultNotificationBanners)
        {
            return;
        }

        _dispatcher.TryEnqueue(() =>
        {
            _overlaySuppressor.ScanAndSuppressVisibleOverlays();
            _toastSuppressSweepsRemaining = 4;
            _toastSuppressSweepTimer?.Start();
        });
    }

    private void OnNotificationReceived(object? sender, SystemNotificationItem item)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_enableSystemIntegration &&
                (_settingsService.Current.SuppressDefaultNotificationBanners ||
                 _settingsService.Current.RedirectExternalNotificationPopups))
            {
                _overlaySuppressor.ScanAndSuppressVisibleOverlays();
                _toastSuppressSweepsRemaining = 4;
                _toastSuppressSweepTimer?.Start();
            }

            if (!_settingsService.Current.ShowSystemNotifications)
            {
                return;
            }

            _hasUnreadNotifications = _activeTab != IslandTab.Notifications || !_isExpanded;
            RefreshNotificationsListUi();
            UpdateThemeIcons(_settingsService.Current);
            UpdateHeaderBadgeText();

            if (!_isExpanded)
            {
                ShowIncomingNotificationBanner(item, isPreview: false);
            }
            else if (_activeTab == IslandTab.Notifications)
            {
                ShowToast($"{item.AppName}: {item.Title}");
            }
        });
    }

    private void OnNotificationsHistoryChanged(object? sender, EventArgs e)
    {
        _dispatcher.TryEnqueue(() =>
        {
            RefreshNotificationsListUi();
            UpdateHeaderBadgeText();
        });
    }

    private IReadOnlyList<SystemNotificationItem> GetNotificationItems() =>
        _previewNotifications.Count > 0 ? _previewNotifications : _notificationService.GetRecent();

    private void ShowIncomingNotificationBanner(SystemNotificationItem item, bool isPreview)
    {
        _notificationTimer?.Stop();
        _flyoutTimer?.Stop();
        _toastTimer?.Stop();
        _activeFlyoutKind = null;
        _isToastVisible = false;
        _activeNotification = item;

        var (glyph, accent) = GetNotificationVisual(item);

        IdleOnlyClockContainer.Visibility = Visibility.Collapsed;
        CollapsedArtBorder.Visibility = Visibility.Visible;
        CollapsedArtImage.Visibility = Visibility.Collapsed;
        CollapsedIdleGlyph.Glyph = glyph;
        CollapsedIdleGlyph.Foreground = new SolidColorBrush(accent);
        CollapsedIdleGlyph.Visibility = Visibility.Visible;

        CollapsedCenterStack.Visibility = Visibility.Visible;
        CollapsedTitleText.Text = string.Equals(item.AppName, item.Title, StringComparison.OrdinalIgnoreCase)
            ? item.Title
            : $"{item.AppName} · {item.Title}";

        if (!string.IsNullOrWhiteSpace(item.Body))
        {
            CollapsedSubtitleText.Text = item.Body;
            CollapsedSubtitleText.Visibility = Visibility.Visible;
        }
        else
        {
            CollapsedSubtitleText.Text = string.Empty;
            CollapsedSubtitleText.Visibility = Visibility.Collapsed;
        }

        CollapsedFlyoutBar.Visibility = Visibility.Collapsed;
        CollapsedFlyoutValueText.Text = FormatRelativeTime(item.Timestamp);
        CollapsedFlyoutValueText.Visibility = Visibility.Visible;
        EqualizerBars.Visibility = Visibility.Collapsed;
        MediaPrivacyDotsPanel.Visibility = Visibility.Collapsed;

        UpdateTargetGeometry(animate: !isPreview);
        EvaluateAutoVisibility();

        if (!isPreview && _notificationTimer is not null)
        {
            _notificationTimer.Interval = TimeSpan.FromMilliseconds(4500);
            _notificationTimer.Start();
        }
    }

    private void RefreshNotificationsListUi()
    {
        var items = GetNotificationItems();
        NotificationsItemsPanel.Children.Clear();
        NotificationsEmptyPanel.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var item in items)
        {
            NotificationsItemsPanel.Children.Add(CreateNotificationCard(item));
        }
    }

    private static (string Glyph, Color Accent) GetNotificationVisual(SystemNotificationItem item)
    {
        if (item.AppId.StartsWith("sheed.", StringComparison.OrdinalIgnoreCase))
        {
            var isWarning =
                item.Title.Contains("آلودگی", StringComparison.OrdinalIgnoreCase) ||
                item.Title.Contains("مسدود", StringComparison.OrdinalIgnoreCase) ||
                item.Title.Contains("خطا", StringComparison.OrdinalIgnoreCase);

            var color = isWarning
                ? Color.FromArgb(255, 251, 191, 36)
                : Color.FromArgb(255, 52, 211, 153);
            return ("\uEA18", color);
        }

        return ("\uEA8F", Color.FromArgb(255, 96, 165, 250));
    }

    private static void TryOpenNotificationSourceApp(SystemNotificationItem item)
    {
        if (!item.AppId.StartsWith("sheed.", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var exePath = item.AppId.Equals("sheed.store", StringComparison.OrdinalIgnoreCase)
            ? @"C:\Program Files (x86)\SheedSoft\SheedStore\SheedStore.exe"
            : @"C:\Program Files (x86)\SheedSoft\Antivirus\SheedAntivirus.exe";

        if (!File.Exists(exePath))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private UIElement CreateNotificationCard(SystemNotificationItem item)
    {
        var (glyph, accent) = GetNotificationVisual(item);
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var badge = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Color.FromArgb(38, accent.R, accent.G, accent.B)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon
            {
                FontFamily = new FontFamily("Segoe Fluent Icons"),
                Glyph = glyph,
                FontSize = 13,
                Foreground = new SolidColorBrush(accent),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        stack.Children.Add(new TextBlock
        {
            Text = item.Title,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(245, 255, 255, 255)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        if (!string.IsNullOrWhiteSpace(item.Body))
        {
            stack.Children.Add(new TextBlock
            {
                Text = item.Body,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(205, 255, 255, 255)),
                MaxLines = 2,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }

        stack.Children.Add(new TextBlock
        {
            Text = $"{item.AppName} · {FormatRelativeTime(item.Timestamp)}",
            FontSize = 10.5,
            Foreground = new SolidColorBrush(Color.FromArgb(145, 255, 255, 255))
        });

        Grid.SetColumn(badge, 0);
        Grid.SetColumn(stack, 1);
        row.Children.Add(badge);
        row.Children.Add(stack);

        var card = new Border
        {
            Padding = new Thickness(9, 7, 9, 7),
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = row
        };
        if (item.AppId.StartsWith("sheed.", StringComparison.OrdinalIgnoreCase))
        {
            ToolTipService.SetToolTip(card, "Click to open Sheed");
            card.PointerPressed += (_, _) => TryOpenNotificationSourceApp(item);
        }
        ApplyTypographyRecursive(card, new HashSet<DependencyObject>());
        return card;
    }

    private void NotificationsClearButton_Click(object sender, RoutedEventArgs e)
    {
        _previewNotifications.Clear();
        _notificationService.ClearRecent();
        _hasUnreadNotifications = false;
        RefreshNotificationsListUi();
        UpdateThemeIcons(_settingsService.Current);
        UpdateHeaderBadgeText();
    }

    private void ShowSystemFlyout(
        FlyoutKind kind,
        string title,
        string valueText,
        double percent,
        string glyph,
        Color accent)
    {
        _flyoutTimer?.Stop();
        _toastTimer?.Stop();
        _notificationTimer?.Stop();
        _isToastVisible = false;
        _activeNotification = null;
        _activeFlyoutKind = kind;

        IdleOnlyClockContainer.Visibility = Visibility.Collapsed;
        CollapsedArtBorder.Visibility = Visibility.Visible;
        CollapsedArtImage.Visibility = Visibility.Collapsed;
        CollapsedIdleGlyph.Glyph = glyph;
        CollapsedIdleGlyph.Foreground = new SolidColorBrush(accent);
        CollapsedIdleGlyph.Visibility = Visibility.Visible;

        CollapsedCenterStack.Visibility = Visibility.Visible;
        CollapsedTitleText.Text = title;
        CollapsedSubtitleText.Visibility = Visibility.Collapsed;
        CollapsedFlyoutBar.Value = Math.Clamp(percent, 0, 100);
        CollapsedFlyoutBar.Foreground = new SolidColorBrush(accent);
        CollapsedFlyoutBar.Visibility = Visibility.Visible;

        CollapsedFlyoutValueText.Text = valueText;
        CollapsedFlyoutValueText.Visibility = Visibility.Visible;
        EqualizerBars.Visibility = Visibility.Collapsed;
        MediaPrivacyDotsPanel.Visibility = Visibility.Collapsed;

        UpdateTargetGeometry(animate: true);
        EvaluateAutoVisibility();
        if (_flyoutTimer is not null)
        {
            _flyoutTimer.Interval = TimeSpan.FromMilliseconds(1800);
            _flyoutTimer.Start();
        }
    }

    // ===================== CAMERA MIRROR =====================

    private async Task ToggleCameraMirrorAsync()
    {
        if (_isCameraMirrorOpen)
        {
            await StopCameraMirrorAsync();
            return;
        }

        _isCameraMirrorOpen = true;
        CameraMirrorFrame.Visibility = Visibility.Visible;
        CameraMirrorBtnLabel.Text = "Close";
        CameraMirrorStatusText.Text = "Starting camera...";
        CameraMirrorStatusText.Visibility = Visibility.Visible;
        UpdateTargetGeometry(animate: true);

        _privacyService.IsOwnCameraMirrorActive = true;
        var started = await _cameraMirror.StartAsync();
        if (!started || !_isCameraMirrorOpen)
        {
            _privacyService.IsOwnCameraMirrorActive = false;
            CameraMirrorStatusText.Text = _cameraMirror.LastError ?? "Camera unavailable.";
            return;
        }

        CameraMirrorStatusText.Visibility = Visibility.Collapsed;
    }

    private async Task StopCameraMirrorAsync()
    {
        if (!_isCameraMirrorOpen && !_cameraMirror.IsRunning)
        {
            return;
        }

        _isCameraMirrorOpen = false;
        _privacyService.IsOwnCameraMirrorActive = false;
        CameraMirrorFrame.Visibility = Visibility.Collapsed;
        CameraMirrorBtnLabel.Text = "Mirror";
        await _cameraMirror.StopAsync();
        UpdateTargetGeometry(animate: true);
    }

    // ===================== TIMERS, STATE & HOTKEYS =====================

    private void OnPeriodicTick()
    {
        UpdatePeriodicTickInterval();
        if (_isHidden)
        {
            return;
        }

        var nowStr = DateTime.Now.ToString("HH:mm:ss");
        if (!string.Equals(_lastClockText, nowStr, StringComparison.Ordinal))
        {
            _lastClockText = nowStr;
            IdleOnlyClockText.Text = nowStr;
            IdleOnlyClockShadowText.Text = nowStr;
        }

        if (_currentTrack.PlaybackState != MediaPlaybackState.Playing)
        {
            EqBar1Scale.ScaleY = 0.28;
            EqBar2Scale.ScaleY = 0.45;
            EqBar3Scale.ScaleY = 0.30;
            EqBar4Scale.ScaleY = 0.38;
        }

        UpdateTimelineUi();
    }

    private void UpdatePeriodicTickInterval()
    {
        if (_tickTimer is null)
        {
            return;
        }

        var targetMs = !_isHidden && (IsMediaActive || _screenRecorder.IsRecording) ? 250 : 1000;
        var currentMs = (int)_tickTimer.Interval.TotalMilliseconds;
        if (currentMs != targetMs)
        {
            _tickTimer.Interval = TimeSpan.FromMilliseconds(targetMs);
        }
    }

    private void UpdateEqualizerAnimationFrame()
    {
        var t = _playbackAnimSeconds;
        EqBar1Scale.ScaleY = 0.26 + 0.68 * (0.5 + 0.5 * Math.Sin(t * 7.2));
        EqBar2Scale.ScaleY = 0.30 + 0.70 * (0.5 + 0.5 * Math.Sin(t * 8.6 + 1.4));
        EqBar3Scale.ScaleY = 0.24 + 0.72 * (0.5 + 0.5 * Math.Sin(t * 6.4 + 2.9));
        EqBar4Scale.ScaleY = 0.28 + 0.68 * (0.5 + 0.5 * Math.Sin(t * 7.9 + 4.1));
    }

    private void UpdateTimelineUi()
    {
        if (!_currentTrack.HasTrack || _currentTrack.Duration <= TimeSpan.Zero)
        {
            SetMediaTimeTexts("0:00", "-0:00");
            UpdateWaveformBars(0.0, animatePulse: false);
            return;
        }

        var duration = _currentTrack.Duration;
        var pos = _isUserScrubbing
            ? TimeSpan.FromSeconds(_scrubFraction * duration.TotalSeconds)
            : _currentTrack.InterpolatePosition(DateTimeOffset.UtcNow);
        var remaining = duration - pos;
        if (remaining < TimeSpan.Zero)
        {
            remaining = TimeSpan.Zero;
        }

        SetMediaTimeTexts(FormatTime(pos), $"-{FormatTime(remaining)}");

        if (_isExpanded && _activeTab == IslandTab.Media)
        {
            var progress = _isUserScrubbing
                ? _scrubFraction
                : Math.Clamp(pos.TotalSeconds / Math.Max(1.0, duration.TotalSeconds), 0.0, 1.0);
            UpdateWaveformBars(progress, animatePulse: !_isUserScrubbing && _currentTrack.PlaybackState == MediaPlaybackState.Playing);

            if (_isLyricsOpen && _currentLyrics.HasSyncedLyrics)
            {
                UpdateActiveLyricLine(pos);
            }
        }
    }

    private void SetMediaTimeTexts(string elapsed, string remaining)
    {
        if (!string.Equals(_lastElapsedText, elapsed, StringComparison.Ordinal))
        {
            _lastElapsedText = elapsed;
            ElapsedTimeText.Text = elapsed;
        }
        if (!string.Equals(_lastRemainingText, remaining, StringComparison.Ordinal))
        {
            _lastRemainingText = remaining;
            RemainingTimeText.Text = remaining;
        }
    }

    private void UpdateActiveLyricLine(TimeSpan position)
    {
        var idx = _currentLyrics.FindActiveLineIndex(position);
        if (idx == _activeLyricIndex)
        {
            return;
        }

        _activeLyricIndex = idx;
        var accent = _currentTrack.Palette.Accent;

        for (var i = 0; i < _lyricEntries.Count; i++)
        {
            var entry = _lyricEntries[i];
            if (i == idx)
            {
                entry.Text.Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255));
                entry.Text.FontWeight = FontWeights.SemiBold;
                entry.Text.FontFamily = _currentFontFamily;
                entry.Text.FontSize = ScaleTypographySize(14.5);
                entry.Text.SetValue(BaselineFontSizeProperty, 14.5);
                entry.Indicator.Opacity = 1;
                entry.Button.Background = new SolidColorBrush(Color.FromArgb(34, accent.R, accent.G, accent.B));
            }
            else if (idx >= 0 && i < idx)
            {
                entry.Text.Foreground = new SolidColorBrush(Color.FromArgb(105, 255, 255, 255));
                entry.Text.FontWeight = FontWeights.Normal;
                entry.Text.FontFamily = _currentFontFamily;
                entry.Text.FontSize = ScaleTypographySize(13.5);
                entry.Text.SetValue(BaselineFontSizeProperty, 13.5);
                entry.Indicator.Opacity = 0;
                entry.Button.Background = new SolidColorBrush(Color.FromArgb(0, 255, 255, 255));
            }
            else
            {
                entry.Text.Foreground = new SolidColorBrush(Color.FromArgb(175, 255, 255, 255));
                entry.Text.FontWeight = FontWeights.Normal;
                entry.Text.FontFamily = _currentFontFamily;
                entry.Text.FontSize = ScaleTypographySize(13.5);
                entry.Text.SetValue(BaselineFontSizeProperty, 13.5);
                entry.Indicator.Opacity = 0;
                entry.Button.Background = new SolidColorBrush(Color.FromArgb(0, 255, 255, 255));
            }
        }

        if (idx >= 0 && idx < _lyricEntries.Count && DateTimeOffset.UtcNow > _manualLyricsScrollUntil)
        {
            var activeBtn = _lyricEntries[idx].Button;
            try
            {
                var transform = activeBtn.TransformToVisual(LyricsItemsPanel);
                var pt = transform.TransformPoint(new Windows.Foundation.Point(0, 0));
                var targetOffset = Math.Max(0, pt.Y - (LyricsScrollViewer.ViewportHeight * 0.35));
                LyricsScrollViewer.ChangeView(null, targetOffset, null, disableAnimation: false);
            }
            catch
            {
            }
        }
    }

    private void OnHotkeyPressed(object? sender, HotkeyAction action)
    {
        _dispatcher.TryEnqueue(async () =>
        {
            switch (action)
            {
                case HotkeyAction.ToggleIsland:
                    _isManuallyHidden = false;
                    _visibilityController.TriggerPeek(DateTimeOffset.UtcNow, _settingsService.Current.TopEdgeRevealSeconds);
                    EvaluateAutoVisibility();
                    if (_isHidden || _isSlidingOut)
                    {
                        SetWindowHidden(false);
                        SetExpanded(true);
                    }
                    else
                    {
                        ToggleExpanded();
                    }
                    break;

                case HotkeyAction.PlayPauseMedia:
                    await _mediaService.TogglePlayPauseAsync();
                    ShowToast(_currentTrack.PlaybackState == MediaPlaybackState.Playing ? "Paused" : "Playing");
                    break;

                case HotkeyAction.ToggleMicMute:
                    ToggleGlobalMicWithFlyout();
                    break;

                case HotkeyAction.ToggleIslandVisibility:
                    ToggleVisibility();
                    break;

                case HotkeyAction.PickHexColor:
                    HandlePickHexColorHotkey();
                    break;

                case HotkeyAction.CaptureScreenshot:
                    await RunSnipCaptureAsync();
                    break;
            }
        });
    }

    // ===================== PHASE 3: SCREENSHOT, SNIP, COLOR PICKER, RECORDING & AGENTS =====================

    private void UpdateLocalEndpointUi(IslandSettings settings)
    {
        if (!settings.EnableLocalServer)
        {
            LocalServerEndpointBadge.Text = "Server Off";
            return;
        }

        if (!_enableSystemIntegration)
        {
            LocalServerEndpointBadge.Text = $"127.0.0.1:{settings.LocalServerPort}";
            return;
        }

        LocalServerEndpointBadge.Text = _localServer.IsRunning
            ? $"127.0.0.1:{_localServer.Port}"
            : $"Port {settings.LocalServerPort} busy";
    }

    private IReadOnlyList<BuildOrAgentStatusItem> GetToolsStatusItems() =>
        _previewStatusItems.Count > 0 ? _previewStatusItems : _statusBoard.GetAll();

    private void OnStatusBoardChanged(object? sender, EventArgs e)
    {
        _dispatcher.TryEnqueue(() =>
        {
            RefreshToolsStatusListUi();
            UpdateThemeIcons(_settingsService.Current);
            UpdateHeaderBadgeText();
        });
    }

    private void OnStatusBoardItemUpserted(object? sender, BuildOrAgentStatusItem item)
    {
        _dispatcher.TryEnqueue(() =>
        {
            RefreshToolsStatusListUi();
            UpdateThemeIcons(_settingsService.Current);
            UpdateHeaderBadgeText();

            if (!item.IsAgent)
            {
                var summary = string.IsNullOrWhiteSpace(item.Detail)
                    ? item.Title
                    : $"{item.Title} · {item.Detail}";
                ShowToast(summary);
            }
        });
    }

    private void OnRecordingElapsedUpdated(object? sender, TimeSpan elapsed)
    {
        _dispatcher.TryEnqueue(() =>
        {
            _recordingElapsed = elapsed;
            UpdateRecordingUi();
        });
    }

    private void UpdateRecordingUi()
    {
        if (_enableSystemIntegration)
        {
            _privacyService.IsOwnScreenRecordingActive = _screenRecorder.IsRecording;
            _privacyService.Refresh();
        }

        if (_screenRecorder.IsRecording)
        {
            RecordButtonText.Text = $"Stop {FormatTime(_recordingElapsed)}";
            RecordButton.Background = new SolidColorBrush(Color.FromArgb(95, 244, 63, 94));
            RecordButtonGlyph.Glyph = "\uE71A";
        }
        else
        {
            RecordButtonText.Text = "Record MP4";
            RecordButton.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
            RecordButtonGlyph.Glyph = "\uE7C8";
        }

        UpdateThemeIcons(_settingsService.Current);
        if (_activeTab == IslandTab.Tools)
        {
            UpdateHeaderBadgeText();
        }
        if (!_isExpanded && !_isToastVisible && !_activeFlyoutKind.HasValue && _activeNotification is null)
        {
            UpdateCollapsedStateUi();
            UpdateTargetGeometry(animate: true);
        }
    }

    private void RefreshToolsStatusListUi()
    {
        var items = GetToolsStatusItems();
        ToolsStatusItemsPanel.Children.Clear();
        ToolsStatusEmptyPanel.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var item in items)
        {
            ToolsStatusItemsPanel.Children.Add(CreateStatusCard(item));
        }
    }

    private UIElement CreateStatusCard(BuildOrAgentStatusItem item)
    {
        var accent = item.State switch
        {
            AgentRunState.Running => Color.FromArgb(255, 167, 139, 250),
            AgentRunState.Success => Color.FromArgb(255, 52, 211, 153),
            AgentRunState.Error => Color.FromArgb(255, 248, 113, 113),
            AgentRunState.Warning => Color.FromArgb(255, 251, 191, 36),
            AgentRunState.Idle => Color.FromArgb(255, 148, 163, 184),
            _ => Color.FromArgb(255, 96, 165, 250)
        };

        var glyph = item.IsAgent
            ? "\uE99A"
            : item.State switch
            {
                AgentRunState.Running => "\uE768",
                AgentRunState.Success => "\uE73E",
                AgentRunState.Error => "\uEA39",
                AgentRunState.Warning => "\uE7BA",
                _ => "\uE756"
            };

        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var badge = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Color.FromArgb(40, accent.R, accent.G, accent.B)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon
            {
                FontFamily = new FontFamily("Segoe Fluent Icons"),
                Glyph = glyph,
                FontSize = 13,
                Foreground = new SolidColorBrush(accent),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        stack.Children.Add(new TextBlock
        {
            Text = item.Title,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(245, 255, 255, 255)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var detailParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(item.Detail)) detailParts.Add(item.Detail);
        if (item.ProgressPercent.HasValue) detailParts.Add($"{item.ProgressPercent.Value}%");
        detailParts.Add(item.Source);

        stack.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", detailParts),
            FontSize = 10.5,
            Foreground = new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        if (item.ProgressPercent.HasValue)
        {
            stack.Children.Add(new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = item.ProgressPercent.Value,
                Height = 3,
                Foreground = new SolidColorBrush(accent),
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255))
            });
        }

        var stateLabel = new Border
        {
            Padding = new Thickness(7, 2, 7, 2),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(34, accent.R, accent.G, accent.B)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = item.State.ToString(),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(accent)
            }
        };

        Grid.SetColumn(badge, 0);
        Grid.SetColumn(stack, 1);
        Grid.SetColumn(stateLabel, 2);
        row.Children.Add(badge);
        row.Children.Add(stack);
        row.Children.Add(stateLabel);

        var card = new Border
        {
            Padding = new Thickness(9, 7, 9, 7),
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = row
        };
        ApplyTypographyRecursive(card, new HashSet<DependencyObject>());
        return card;
    }

    private async Task RunFullScreenshotAsync()
    {
        var hwnd = IslandWindowInterop.GetHwnd(this);
        var bounds = ScreenCaptureService.GetMonitorPixelBounds(hwnd);

        var wasVisible = !_isHidden;
        var appWindow = IslandWindowInterop.GetAppWindow(this);
        if (wasVisible)
        {
            appWindow.Hide();
            await Task.Delay(130);
        }

        var saved = await _screenCapture.CaptureRegionToPngAndClipboardAsync(
            bounds.Left, bounds.Top, bounds.Width, bounds.Height, "Screenshot");

        if (wasVisible)
        {
            appWindow.Show(activateWindow: false);
            IslandWindowInterop.EnsureTopmost(this);
            SyncImmediateWindowGeometry();
        }

        if (saved is not null && _enableSystemIntegration)
        {
            _privacyService.RecordScreenActivity("DynamicNotifier Snip");
            _privacyService.Refresh();
        }

        _ = _clipboardMonitor.OnClipboardUpdatedAsync();
        ShowToast(saved is not null ? $"Saved {Path.GetFileName(saved.Value.FilePath)}" : "Screenshot failed");
    }

    private async Task RunSnipCaptureAsync()
    {
        var hwnd = IslandWindowInterop.GetHwnd(this);
        var appWindow = IslandWindowInterop.GetAppWindow(this);
        var wasVisible = !_isHidden;
        if (wasVisible)
        {
            appWindow.Hide();
            await Task.Delay(60);
        }

        var overlay = new SnipOverlayWindow(CaptureOverlayMode.RegionSnip, hwnd);
        overlay.Activate();
        var result = await overlay.WaitForResultAsync();

        if (!result.Cancelled)
        {
            await Task.Delay(80);
            var saved = await _screenCapture.CaptureRegionToPngAndClipboardAsync(
                result.LeftPx, result.TopPx, result.WidthPx, result.HeightPx,
                result.CaptureFullMonitor ? "Screenshot" : "Snip");

            if (wasVisible || _settingsService.Current.ShowOnlyOnDesktop)
            {
                _visibilityController.TriggerPeek(DateTimeOffset.UtcNow, _settingsService.Current.TopEdgeRevealSeconds);
                if (wasVisible)
                {
                    appWindow.Show(activateWindow: false);
                    IslandWindowInterop.EnsureTopmost(this);
                    SyncImmediateWindowGeometry();
                }
            }

            if (saved is not null && _enableSystemIntegration)
            {
                _privacyService.RecordScreenActivity("DynamicNotifier Snip");
                _privacyService.Refresh();
            }

            _ = _clipboardMonitor.OnClipboardUpdatedAsync();
            ShowToast(saved is not null ? $"Snip copied ({saved.Value.Width}×{saved.Value.Height})" : "Capture failed");
        }
        else if (wasVisible)
        {
            appWindow.Show(activateWindow: false);
            IslandWindowInterop.EnsureTopmost(this);
            SyncImmediateWindowGeometry();
        }
    }

    private async Task RunInteractiveColorPickerAsync()
    {
        var hwnd = IslandWindowInterop.GetHwnd(this);
        var overlay = new SnipOverlayWindow(CaptureOverlayMode.ColorPicker, hwnd);
        overlay.Activate();
        var result = await overlay.WaitForResultAsync();

        if (!_isHidden)
        {
            IslandWindowInterop.EnsureTopmost(this);
        }

        if (!result.Cancelled && result.SampledColor is { } color)
        {
            CopyHexColorAndNotify(color);
        }
    }

    private void CopyHexColorAndNotify(RgbColor color)
    {
        var hex = color.ToHex();
        try
        {
            var pkg = new DataPackage();
            pkg.SetText(hex);
            Clipboard.SetContent(pkg);
            Clipboard.Flush();
        }
        catch
        {
        }

        LastPickedColorSwatch.Background = new SolidColorBrush(Color.FromArgb(255, color.R, color.G, color.B));
        ColorPickerButtonText.Text = hex;
        _ = _clipboardMonitor.OnClipboardUpdatedAsync();
        ShowToast($"Copied {hex}");
    }

    private async Task ToggleRecordingAsync()
    {
        if (_screenRecorder.IsRecording)
        {
            RecordButton.IsEnabled = false;
            var savedPath = await _screenRecorder.StopAsync();
            RecordButton.IsEnabled = true;
            _recordingElapsed = TimeSpan.Zero;
            UpdateRecordingUi();
            ShowToast(savedPath is not null ? $"Saved {Path.GetFileName(savedPath)}" : "Recording stopped");
            return;
        }

        var hwnd = IslandWindowInterop.GetHwnd(this);
        var bounds = ScreenCaptureService.GetMonitorPixelBounds(hwnd);
        _recordingElapsed = TimeSpan.Zero;
        var started = await _screenRecorder.StartAsync(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        UpdateRecordingUi();
        ShowToast(started ? "Recording screen to MP4..." : "Could not start recorder");
    }

    private async void FullShotButton_Click(object sender, RoutedEventArgs e) => await RunFullScreenshotAsync();
    private async void SnipButton_Click(object sender, RoutedEventArgs e) => await RunSnipCaptureAsync();
    private async void RecordButton_Click(object sender, RoutedEventArgs e) => await ToggleRecordingAsync();
    private async void ColorPickerButton_Click(object sender, RoutedEventArgs e) => await RunInteractiveColorPickerAsync();

    private void ToolsClearStatusesButton_Click(object sender, RoutedEventArgs e)
    {
        _previewStatusItems.Clear();
        _statusBoard.ClearManualStatuses();
        RefreshToolsStatusListUi();
        UpdateThemeIcons(_settingsService.Current);
        UpdateHeaderBadgeText();
    }

    private void ToggleGlobalMicWithFlyout()
    {
        var muted = _coreAudioService.ToggleGlobalMicMute();
        if (_isExpanded)
        {
            ShowToast(muted ? "Mic Muted" : "Mic Live");
        }
        else if (_settingsService.Current.ShowSystemFlyouts)
        {
            ShowSystemFlyout(
                FlyoutKind.MicMute,
                muted ? "Microphone Muted" : "Microphone Live",
                muted ? "Muted" : "Live",
                muted ? 0 : 100,
                muted ? "\uEC54" : "\uE720",
                muted ? Color.FromArgb(255, 248, 113, 113) : Color.FromArgb(255, 52, 211, 153));
        }
    }

    private void HandlePickHexColorHotkey()
    {
        var sampled = IslandWindowInterop.SampleCursorPixelColor();
        if (sampled is null)
        {
            ShowToast("Could not read cursor pixel");
            return;
        }

        CopyHexColorAndNotify(sampled.Value);
    }

    private void ShowToast(string message)
    {
        _toastTimer?.Stop();
        _flyoutTimer?.Stop();
        _notificationTimer?.Stop();
        _activeFlyoutKind = null;
        _activeNotification = null;
        _isToastVisible = true;

        if (_isExpanded)
        {
            ActionToastText.Text = message;
            ActionToastPill.Visibility = Visibility.Visible;
        }
        else
        {
            IdleOnlyClockContainer.Visibility = Visibility.Collapsed;
            CollapsedArtBorder.Visibility = Visibility.Visible;
            CollapsedIdleGlyph.Glyph = "\uE946";
            CollapsedIdleGlyph.Foreground = new SolidColorBrush(Color.FromArgb(238, 255, 255, 255));
            CollapsedIdleGlyph.Visibility = Visibility.Visible;
            CollapsedArtImage.Visibility = Visibility.Collapsed;

            CollapsedCenterStack.Visibility = Visibility.Visible;
            CollapsedTitleText.Text = message;
            CollapsedSubtitleText.Visibility = Visibility.Collapsed;
            CollapsedFlyoutBar.Visibility = Visibility.Collapsed;
            CollapsedFlyoutValueText.Visibility = Visibility.Collapsed;
            EqualizerBars.Visibility = Visibility.Collapsed;
            ApplyPrivacyUi(_privacyStatus);
            UpdateTargetGeometry(animate: true);
        }

        if (_toastTimer is not null)
        {
            _toastTimer.Interval = TimeSpan.FromMilliseconds(1800);
            _toastTimer.Start();
        }
        EvaluateAutoVisibility();
    }

    private void UpdateCollapsedStateUi()
    {
        if (_isToastVisible || _activeFlyoutKind.HasValue || _activeNotification is not null)
        {
            return;
        }

        CollapsedSubtitleText.Visibility = Visibility.Collapsed;
        CollapsedFlyoutBar.Visibility = Visibility.Collapsed;
        CollapsedFlyoutValueText.Visibility = Visibility.Collapsed;
        CollapsedIdleGlyph.Foreground = new SolidColorBrush(Color.FromArgb(238, 255, 255, 255));

        if (IsMediaActive)
        {
            IdleOnlyClockContainer.Visibility = Visibility.Collapsed;
            CollapsedArtBorder.Visibility = Visibility.Visible;
            if (_currentTrack.ThumbnailBytes is { Length: > 0 } && CollapsedArtImage.Source is not null)
            {
                CollapsedArtImage.Visibility = Visibility.Visible;
                CollapsedIdleGlyph.Visibility = Visibility.Collapsed;
            }
            else
            {
                CollapsedArtImage.Visibility = Visibility.Collapsed;
                CollapsedIdleGlyph.Glyph = "\uE8D6";
                CollapsedIdleGlyph.Visibility = Visibility.Visible;
            }

            CollapsedCenterStack.Visibility = Visibility.Visible;
            CollapsedTitleText.Text = _currentTrack.Title;
            EqualizerBars.Visibility = Visibility.Visible;
            MediaPrivacyDotsPanel.Visibility = _settingsService.Current.ShowPrivacyDots && _privacyStatus.AnyActive
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        else if (_screenRecorder.IsRecording)
        {
            IdleOnlyClockContainer.Visibility = Visibility.Collapsed;
            CollapsedArtBorder.Visibility = Visibility.Visible;
            CollapsedArtImage.Visibility = Visibility.Collapsed;
            CollapsedIdleGlyph.Glyph = "\uE7C8";
            CollapsedIdleGlyph.Foreground = new SolidColorBrush(Color.FromArgb(255, 244, 63, 94));
            CollapsedIdleGlyph.Visibility = Visibility.Visible;

            CollapsedCenterStack.Visibility = Visibility.Visible;
            CollapsedTitleText.Text = $"Recording · {FormatTime(_recordingElapsed)}";
            CollapsedFlyoutValueText.Text = "REC";
            CollapsedFlyoutValueText.Visibility = Visibility.Visible;
            EqualizerBars.Visibility = Visibility.Collapsed;
            MediaPrivacyDotsPanel.Visibility = Visibility.Collapsed;
        }
        else
        {
            IdleOnlyClockContainer.Visibility = Visibility.Visible;
            CollapsedArtBorder.Visibility = Visibility.Collapsed;
            CollapsedCenterStack.Visibility = Visibility.Collapsed;
            EqualizerBars.Visibility = Visibility.Collapsed;
            MediaPrivacyDotsPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void SelectTab(IslandTab tab)
    {
        if (_activeTab == tab)
        {
            return;
        }

        if (_activeTab == IslandTab.Calls && tab != IslandTab.Calls)
        {
            _ = StopCameraMirrorAsync();
        }

        _activeTab = tab;
        MediaTabContent.Visibility = tab == IslandTab.Media ? Visibility.Visible : Visibility.Collapsed;
        ClipboardTabContent.Visibility = tab == IslandTab.Clipboard ? Visibility.Visible : Visibility.Collapsed;
        ControlsTabContent.Visibility = tab == IslandTab.Controls ? Visibility.Visible : Visibility.Collapsed;
        CallsTabContent.Visibility = tab == IslandTab.Calls ? Visibility.Visible : Visibility.Collapsed;
        NotificationsTabContent.Visibility = tab == IslandTab.Notifications ? Visibility.Visible : Visibility.Collapsed;
        ToolsTabContent.Visibility = tab == IslandTab.Tools ? Visibility.Visible : Visibility.Collapsed;

        if (tab == IslandTab.Clipboard)
        {
            UpdateClipboardFilterButtons();
            RefreshClipboardListUi();
        }
        else if (tab == IslandTab.Notifications)
        {
            _hasUnreadNotifications = false;
            RefreshNotificationsListUi();
        }
        else if (tab == IslandTab.Tools)
        {
            RefreshToolsStatusListUi();
        }
        else if (tab == IslandTab.Media && _isLyricsOpen && _currentTrack.HasTrack)
        {
            _ = FetchLyricsForCurrentTrackAsync();
        }
        else if (tab == IslandTab.Calls && _enableSystemIntegration)
        {
            _privacyService.Refresh();
            var (micPct, micMuted, _) = _coreAudioService.GetMicState();
            UpdateMicUi(micPct, micMuted);
        }

        var settings = _settingsService.Current;
        UpdateMediaAmbientVisibility(settings);

        UpdateThemeIcons(settings);
        UpdateHeaderBadgeText();
        UpdateTargetGeometry(animate: true);
        if (tab == IslandTab.Media)
        {
            UpdateTimelineUi();
        }
        SyncRenderLoopState();
    }

    private void ToggleExpanded() => SetExpanded(!_isExpanded);

    private void SetExpanded(bool expand)
    {
        if (_isExpanded == expand)
        {
            return;
        }

        _isExpanded = expand;
        if (!expand)
        {
            _isPinnedOpen = false;
            _ = StopCameraMirrorAsync();
        }
        else
        {
            _activeFlyoutKind = null;
            _activeNotification = null;
            _isToastVisible = false;
            CollapsedSubtitleText.Visibility = Visibility.Collapsed;
            if (_activeTab == IslandTab.Media && _isLyricsOpen && _currentTrack.HasTrack)
            {
                _ = FetchLyricsForCurrentTrackAsync();
            }
            else if (_activeTab == IslandTab.Clipboard)
            {
                RefreshClipboardListUi();
            }
            else if (_activeTab == IslandTab.Notifications)
            {
                _hasUnreadNotifications = false;
                RefreshNotificationsListUi();
            }
        }

        CollapsedView.Visibility = Visibility.Visible;
        ExpandedView.Visibility = Visibility.Visible;
        UpdateMediaAmbientVisibility();
        if (!expand)
        {
            UpdateCollapsedStateUi();
        }
        else
        {
            UpdateTimelineUi();
        }
        UpdateThemeIcons(_settingsService.Current);
        UpdateHeaderBadgeText();
        UpdateTargetGeometry(animate: true);
        SyncRenderLoopState();
    }

    private void ToggleVisibility()
    {
        _isManuallyHidden = !_isManuallyHidden;
        if (!_isManuallyHidden)
        {
            _visibilityController.TriggerPeek(DateTimeOffset.UtcNow, _settingsService.Current.TopEdgeRevealSeconds);
        }
        EvaluateAutoVisibility();
    }

    private void EvaluateAutoVisibility()
    {
        if (!_enableSystemIntegration)
        {
            return;
        }

        var settings = _settingsService.Current;
        var hwnd = IslandWindowInterop.GetHwnd(this);
        var isDesktopVisible = true;
        var isWallpaperOccluded = false;
        var isCursorAtTopEdge = false;

        var needDesktopVisibility = settings.ShowOnlyOnDesktop && !_isManuallyHidden;
        if (needDesktopVisibility || _wallpaperWindow is not null)
        {
            DesktopVisibilityDetector.InspectMonitorVisibility(hwnd, out var detectedDesktopVisible, out isWallpaperOccluded);
            if (needDesktopVisibility)
            {
                isDesktopVisible = detectedDesktopVisible;
                if (!isDesktopVisible)
                {
                    var notchWidthDip = ComputeNotchTopTriggerWidthDip(settings);
                    isCursorAtTopEdge = DesktopVisibilityDetector.IsCursorAtTopEdgeZone(hwnd, notchWidthDip);
                }
            }
        }

        _wallpaperWindow?.SetPlaybackActive(!isWallpaperOccluded);

        var isCursorInsideWindow = false;
        if (!_isHidden && !_isSlidingOut && Win32Native.GetCursorPos(out var cursorPt) && TryGetVisiblePillScreenRect(hwnd, out var winRect))
        {
            isCursorInsideWindow =
                cursorPt.X >= winRect.Left - 4 &&
                cursorPt.X < winRect.Right + 4 &&
                cursorPt.Y >= winRect.Top - 4 &&
                cursorPt.Y < winRect.Bottom + 4;

            var isLeftMouseDown = (Win32Native.GetAsyncKeyState(Win32Native.VK_LBUTTON) & 0x8000) != 0;
            if (!isCursorInsideWindow && !_isUserScrubbing && !isLeftMouseDown)
            {
                if (_isPointerInside)
                {
                    _isPointerInside = false;
                    _hoverOpenTimer?.Stop();
                }

                if (_isExpanded && !_isPinnedOpen)
                {
                    if (Win32Native.GetForegroundWindow() != hwnd)
                    {
                        SetExpanded(false);
                    }
                    else if (_hoverCloseTimer is not null && !_hoverCloseTimer.IsRunning)
                    {
                        _hoverCloseTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(120, settings.HoverCloseDelayMs));
                        _hoverCloseTimer.Start();
                    }
                }
            }
        }
        else if ((_isHidden || _isSlidingOut) && _isPointerInside)
        {
            _isPointerInside = false;
            _hoverOpenTimer?.Stop();
        }

        var isSettingsOpen = _settingsWindow is not null &&
            !Win32Native.IsIconic(IslandWindowInterop.GetHwnd(_settingsWindow));

        var shouldShow = _visibilityController.EvaluateShouldBeVisible(new VisibilityInput(
            ShowOnlyOnDesktop: settings.ShowOnlyOnDesktop,
            RevealDurationSeconds: settings.TopEdgeRevealSeconds,
            IsDesktopVisible: isDesktopVisible,
            IsCursorAtTopEdge: isCursorAtTopEdge,
            IsPointerInsideIsland: _isPointerInside && isCursorInsideWindow,
            IsExpanded: _isExpanded,
            IsPinnedOpen: _isPinnedOpen,
            IsSettingsOpen: isSettingsOpen,
            IsFlyoutActive: _activeFlyoutKind.HasValue || _activeNotification is not null,
            IsToastActive: _isToastVisible,
            IsManuallyHidden: _isManuallyHidden,
            Now: DateTimeOffset.UtcNow,
            IsPrivacyActive: settings.ShowPrivacyDots && _privacyStatus.AnyActive));

        SetWindowHidden(!shouldShow);

        if (shouldShow && !_isHidden && !_isSlidingOut)
        {
            EnsureTopmostIfObscured(hwnd);
        }
    }

    private void EnsureTopmostIfObscured(IntPtr hwnd)
    {
        if (!_enableSystemIntegration || _isHidden || hwnd == IntPtr.Zero)
        {
            return;
        }

        if (!IslandWindowInterop.HasTopmostStyle(hwnd))
        {
            _lastObscuringHwnd = IntPtr.Zero;
            _lastTopmostPromoteAt = DateTimeOffset.UtcNow;
            IslandWindowInterop.EnsureTopmost(this);
            return;
        }

        if (!TryGetVisiblePillScreenRect(hwnd, out var pillRect))
        {
            return;
        }

        var obscuringHwnd = DesktopVisibilityDetector.FindObscuringWindowAbove(
            hwnd,
            pillRect.Left,
            pillRect.Top,
            pillRect.Right,
            pillRect.Bottom);
        if (obscuringHwnd == IntPtr.Zero)
        {
            _lastObscuringHwnd = IntPtr.Zero;
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if (obscuringHwnd != _lastObscuringHwnd ||
            (now - _lastTopmostPromoteAt).TotalMilliseconds >= 1500)
        {
            _lastObscuringHwnd = obscuringHwnd;
            _lastTopmostPromoteAt = now;
            IslandWindowInterop.EnsureTopmost(this);
        }
    }

    private static double GetNotchEarDip(IslandSettings settings) =>
        settings.Shape == IslandShape.Notch
            ? NotchShapeGeometry.DefaultEarDip * (settings.ScalePercent / 100.0)
            : 0.0;

    private static double GetNormalTopOffsetDip(IslandSettings settings) =>
        settings.Shape == IslandShape.Island
            ? Math.Clamp(settings.IslandTopOffsetDip, 0.0, 60.0)
            : 0.0;

    private static double GetHiddenTopOffsetDip(double heightDip) =>
        -(Math.Max(CollapsedIdleHeightDip, heightDip) + 8.0);

    private void SetWindowHidden(bool hide)
    {
        var hwnd = IslandWindowInterop.GetHwnd(this);
        var appWindow = IslandWindowInterop.GetAppWindow(this);
        var settings = _settingsService.Current;

        if (hide)
        {
            if (_isHidden || _isSlidingOut)
            {
                return;
            }

            _isPointerInside = false;
            _hoverOpenTimer?.Stop();
            _hoverCloseTimer?.Stop();
            if (_isExpanded)
            {
                SetExpanded(false);
            }
            _ = StopCameraMirrorAsync();

            if (!_enableSystemIntegration)
            {
                _isHidden = true;
                appWindow.Hide();
                return;
            }

            _isSlidingOut = true;
            _targetTopOffsetDip = GetHiddenTopOffsetDip(CollapsedIdleHeightDip);
            UpdateTargetGeometry(animate: true);
        }
        else
        {
            if (!_isHidden && !_isSlidingOut)
            {
                return;
            }

            if (_isSlidingOut)
            {
                _isSlidingOut = false;
                _lastObscuringHwnd = IntPtr.Zero;
                IslandWindowInterop.EnsureTopmost(this);
                _targetTopOffsetDip = GetNormalTopOffsetDip(settings);
                UpdateTargetGeometry(animate: true);
                return;
            }

            _isHidden = false;
            _isSlidingOut = false;
            _lastObscuringHwnd = IntPtr.Zero;
            OnPeriodicTick();
            UpdateCollapsedStateUi();

            // Compute collapsed size cleanly tucked above the top edge, then slide down into view.
            UpdateTargetGeometry(animate: false);
            if (_enableSystemIntegration)
            {
                _animTopOffsetDip = GetHiddenTopOffsetDip(_animHeight);
                RootCanvas.Opacity = 0.0;
                ApplyCurrentGeometryToWindow();
                appWindow.Show(activateWindow: false);
                IslandWindowInterop.EnsureTopmost(this);
                _targetTopOffsetDip = GetNormalTopOffsetDip(settings);
                UpdateTargetGeometry(animate: true);
            }
            else
            {
                RootCanvas.Opacity = 1.0;
                appWindow.Show(activateWindow: false);
                SyncImmediateWindowGeometry();
            }
        }
    }

    private double ComputeExpandedContentHeightDip(IslandSettings settings, double contentW)
    {
        var fontExtra = Math.Max(0.0, _currentFontScale - 1.0);
        var fontScaleFactor = 1.0 + fontExtra * 0.42;
        var innerW = Math.Max(200.0, contentW - 32.0);
        var canMeasureExpanded = ExpandedView.Visibility == Visibility.Visible;

        var dockRowH = 28.0;
        if (canMeasureExpanded)
        {
            ExpandedDockRow.Measure(new Windows.Foundation.Size(innerW, 120));
            if (ExpandedDockRow.DesiredSize.Height > 1)
            {
                dockRowH = Math.Ceiling(ExpandedDockRow.DesiredSize.Height);
            }
        }
        var chromeOverhead = 22.0 + dockRowH + 8.0;

        switch (_activeTab)
        {
            case IslandTab.Controls:
            {
                ApplyQuickControlsLayout(settings);
                var baseH = GetControlsTabHeightDip(settings);
                if (canMeasureExpanded && ControlsTabContent.Visibility == Visibility.Visible)
                {
                    ControlsTabContent.Measure(new Windows.Foundation.Size(innerW, 1200));
                    if (ControlsTabContent.DesiredSize.Height > 1)
                    {
                        return Math.Max(baseH, chromeOverhead + Math.Ceiling(ControlsTabContent.DesiredSize.Height) + 6.0);
                    }
                }
                var estPowerH = settings.ShowQuickControlsPowerModes ? 45.0 * fontScaleFactor : 0.0;
                return Math.Max(baseH, chromeOverhead + _quickTileGridMinHeightDip + estPowerH + 6.0);
            }

            case IslandTab.Calls:
            {
                var baseH = _isCameraMirrorOpen ? ExpandedCallsCameraHeightDip : ExpandedCallsHeightDip;
                if (canMeasureExpanded && CallsTabContent.Visibility == Visibility.Visible)
                {
                    CallsTabContent.Measure(new Windows.Foundation.Size(innerW, 1200));
                    if (CallsTabContent.DesiredSize.Height > 1)
                    {
                        return Math.Max(baseH, chromeOverhead + Math.Ceiling(CallsTabContent.DesiredSize.Height) + 6.0);
                    }
                }
                return baseH * fontScaleFactor;
            }

            case IslandTab.Clipboard:
            {
                var minViewport = ExpandedClipboardHeightDip - 58.0 - 38.0;
                if (canMeasureExpanded && ClipboardTabContent.Visibility == Visibility.Visible)
                {
                    ClipboardHeaderRow.Measure(new Windows.Foundation.Size(innerW, 200));
                    var headerH = ClipboardHeaderRow.DesiredSize.Height > 1
                        ? Math.Ceiling(ClipboardHeaderRow.DesiredSize.Height) + 10.0
                        : 38.0;
                    return Math.Max(ExpandedClipboardHeightDip, chromeOverhead + headerH + minViewport);
                }
                return ExpandedClipboardHeightDip * fontScaleFactor;
            }

            case IslandTab.Notifications:
            {
                var minViewport = ExpandedNotificationsHeightDip - 58.0 - 28.0;
                if (canMeasureExpanded && NotificationsTabContent.Visibility == Visibility.Visible)
                {
                    NotificationsHeaderRow.Measure(new Windows.Foundation.Size(innerW, 200));
                    var headerH = NotificationsHeaderRow.DesiredSize.Height > 1
                        ? Math.Ceiling(NotificationsHeaderRow.DesiredSize.Height) + 8.0
                        : 28.0;
                    return Math.Max(ExpandedNotificationsHeightDip * fontScaleFactor, chromeOverhead + headerH + minViewport);
                }
                return ExpandedNotificationsHeightDip * fontScaleFactor;
            }

            case IslandTab.Tools:
            {
                var minListH = ExpandedToolsHeightDip - 58.0 - 80.0;
                if (canMeasureExpanded && ToolsTabContent.Visibility == Visibility.Visible)
                {
                    ToolsActionRow.Measure(new Windows.Foundation.Size(innerW, 240));
                    ToolsHeaderRow.Measure(new Windows.Foundation.Size(innerW, 160));
                    var topRowsH = Math.Ceiling(ToolsActionRow.DesiredSize.Height) + Math.Ceiling(ToolsHeaderRow.DesiredSize.Height);
                    if (topRowsH > 1)
                    {
                        return Math.Max(ExpandedToolsHeightDip * fontScaleFactor, chromeOverhead + topRowsH + 6.0 + minListH);
                    }
                }
                return ExpandedToolsHeightDip * fontScaleFactor;
            }

            default:
            {
                double mediaCoreH;
                if (canMeasureExpanded && MediaTabContent.Visibility == Visibility.Visible)
                {
                    MediaInfoRow.Measure(new Windows.Foundation.Size(innerW, 300));
                    WaveformContainer.Measure(new Windows.Foundation.Size(innerW, 120));
                    MediaVolumeRow.Measure(new Windows.Foundation.Size(innerW, 120));
                    var sum = Math.Ceiling(MediaInfoRow.DesiredSize.Height)
                              + Math.Ceiling(WaveformContainer.DesiredSize.Height)
                              + Math.Ceiling(MediaVolumeRow.DesiredSize.Height);
                    mediaCoreH = sum > 1
                        ? chromeOverhead + sum + 8.0
                        : ExpandedMediaHeightDip * fontScaleFactor;
                }
                else
                {
                    mediaCoreH = ExpandedMediaHeightDip * fontScaleFactor;
                }

                if (_isLyricsOpen)
                {
                    var minLyricsDrawer = 228.0 * fontScaleFactor;
                    return Math.Max(ExpandedLyricsHeightDip * fontScaleFactor, mediaCoreH + minLyricsDrawer);
                }

                return Math.Max(ExpandedMediaHeightDip, mediaCoreH);
            }
        }
    }

    private void UpdateTargetGeometry(bool animate)
    {
        var settings = _settingsService.Current;
        var scale = settings.ScalePercent / 100.0;
        var fontExtra = Math.Max(0.0, _currentFontScale - 1.0);
        var collapsedWidthGrow = 1.0 + fontExtra * 0.55;
        var collapsedHeightGrow = 1.0 + fontExtra * 0.45;

        if (_isExpanded)
        {
            ExpandedView.Visibility = Visibility.Visible;
        }
        else
        {
            CollapsedView.Visibility = Visibility.Visible;
        }

        _expandedContentWidthDip = ComputeExpandedContentWidthDip();
        _expandedContentHeightDip = ComputeExpandedContentHeightDip(settings, _expandedContentWidthDip);
        _expandedStageWidth = _expandedContentWidthDip * scale;
        _expandedStageHeight = _expandedContentHeightDip * scale;

        // Always compute unscaled collapsed dimensions, then scale cleanly with CollapsedViewScale.
        double collapsedContentW;
        double collapsedContentH;
        double collapsedR;
        if (_activeNotification is not null)
        {
            collapsedContentW = CollapsedNotificationWidthDip * collapsedWidthGrow;
            collapsedContentH = (string.IsNullOrWhiteSpace(_activeNotification.Body) ? CollapsedFlyoutHeightDip : CollapsedNotificationHeightDip) * collapsedHeightGrow;
        }
        else if (_activeFlyoutKind.HasValue)
        {
            collapsedContentW = CollapsedFlyoutWidthDip * collapsedWidthGrow;
            collapsedContentH = CollapsedFlyoutHeightDip * collapsedHeightGrow;
        }
        else if (_isToastVisible)
        {
            collapsedContentW = CollapsedToastWidthDip * collapsedWidthGrow;
            collapsedContentH = CollapsedHeightDip * collapsedHeightGrow;
        }
        else
        {
            (collapsedContentW, collapsedContentH) = ComputeBaseCollapsedContentSizeDip(
                settings,
                collapsedWidthGrow,
                collapsedHeightGrow,
                refreshIdleMetrics: true);
        }

        if (CollapsedView.Visibility == Visibility.Visible)
        {
            var prevW = CollapsedView.Width;
            var prevH = CollapsedView.Height;
            CollapsedView.Width = double.NaN;
            CollapsedView.Height = double.NaN;
            CollapsedView.Measure(new Windows.Foundation.Size(collapsedContentW, 240));
            var measuredCollapsedH = Math.Ceiling(CollapsedView.DesiredSize.Height);
            CollapsedView.Width = prevW;
            CollapsedView.Height = prevH;
            if (measuredCollapsedH > 1)
            {
                collapsedContentH = Math.Max(collapsedContentH, measuredCollapsedH + 2.0);
            }
        }

        _collapsedContentWidthDip = collapsedContentW;
        _collapsedContentHeightDip = collapsedContentH;
        _collapsedStageWidth = collapsedContentW * scale;
        _collapsedStageHeight = collapsedContentH * scale;
        collapsedR = _activeNotification is not null
            ? Math.Min(22 * scale, _collapsedStageHeight / 2.0)
            : _collapsedStageHeight / 2.0;

        var earDip = GetNotchEarDip(settings);
        _targetEarDip = earDip;

        if (_isExpanded)
        {
            ExpandedView.Width = _expandedContentWidthDip;
            ExpandedView.Height = _expandedContentHeightDip;
            _targetWidth = _expandedStageWidth + earDip * 2.0;
            _targetHeight = _expandedStageHeight;
            _targetRadius = 24 * scale;
        }
        else
        {
            _targetWidth = _collapsedStageWidth + earDip * 2.0;
            _targetHeight = _collapsedStageHeight;
            _targetRadius = collapsedR;
        }

        _targetTopOffsetDip = _isSlidingOut
            ? GetHiddenTopOffsetDip(Math.Max(CollapsedIdleHeightDip, _targetHeight))
            : GetNormalTopOffsetDip(settings);

        var (hostW, hostH) = _enableSystemIntegration
            ? ComputeFixedEnvelopeDip(settings)
            : (_targetWidth, _targetHeight);

        if (!animate)
        {
            _isGeometryAnimating = false;
            _animWidth = _targetWidth;
            _animHeight = _targetHeight;
            _animRadius = _targetRadius;
            _animEarDip = _targetEarDip;
            _animTopOffsetDip = _targetTopOffsetDip;
            _hostWidthDip = hostW;
            _hostHeightDip = hostH;
            RootCanvas.Opacity = _isSlidingOut ? 0.0 : 1.0;

            CollapsedView.Visibility = _isExpanded ? Visibility.Collapsed : Visibility.Visible;
            CollapsedView.Opacity = _isExpanded ? 0.0 : 1.0;
            CollapsedViewScale.ScaleX = scale;
            CollapsedViewScale.ScaleY = scale;
            ExpandedView.Visibility = _isExpanded ? Visibility.Visible : Visibility.Collapsed;
            ExpandedView.Opacity = _isExpanded ? 1.0 : 0.0;
            ExpandedViewScale.ScaleX = scale;
            ExpandedViewScale.ScaleY = scale;

            ApplyCurrentGeometryToWindow();
            SyncRenderLoopState();
            return;
        }

        // Keep the live HWND fixed at the static top-center envelope so MoveAndResize never races XAML frames.
        _hostWidthDip = hostW;
        _hostHeightDip = hostH;
        if (!_isRenderLoopAttached)
        {
            _lastRenderTimestamp = Stopwatch.GetTimestamp();
        }
        _isGeometryAnimating = true;
        SyncExpandCrossfadeVisuals();
        ApplyCurrentGeometryToWindow();
        SyncRenderLoopState();
    }

    private bool ShouldRunPlaybackAnimation() =>
        !_isHidden &&
        !_isSlidingOut &&
        _currentTrack.PlaybackState == MediaPlaybackState.Playing &&
        ((_isExpanded && _activeTab == IslandTab.Media) ||
         (!_isExpanded && _activeFlyoutKind is null && _activeNotification is null));

    private void SyncRenderLoopState()
    {
        UpdatePeriodicTickInterval();
        var needLoop = _isGeometryAnimating || ShouldRunPlaybackAnimation();
        if (needLoop && !_isRenderLoopAttached)
        {
            _isRenderLoopAttached = true;
            _lastRenderTimestamp = Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += OnCompositionRendering;
        }
        else if (!needLoop && _isRenderLoopAttached)
        {
            _isRenderLoopAttached = false;
            CompositionTarget.Rendering -= OnCompositionRendering;
        }
    }

    private void OnCompositionRendering(object? sender, object e)
    {
        var nowTicks = Stopwatch.GetTimestamp();
        var dt = Math.Clamp((double)(nowTicks - _lastRenderTimestamp) / Stopwatch.Frequency, 0.001, 0.022);
        _lastRenderTimestamp = nowTicks;

        if (_isGeometryAnimating)
        {
            var settings = _settingsService.Current;
            var speedMultiplier = Math.Clamp(settings.AnimationSpeedMultiplier, 0.4, 2.5);
            var factor = 1.0 - Math.Exp(-19.0 * speedMultiplier * dt);
            _animWidth += (_targetWidth - _animWidth) * factor;
            _animHeight += (_targetHeight - _animHeight) * factor;
            _animRadius += (_targetRadius - _animRadius) * factor;
            _animEarDip += (_targetEarDip - _animEarDip) * factor;
            _animTopOffsetDip += (_targetTopOffsetDip - _animTopOffsetDip) * factor;

            var normalTop = GetNormalTopOffsetDip(settings);
            var hiddenTop = GetHiddenTopOffsetDip(Math.Max(CollapsedIdleHeightDip, _animHeight));
            var slideSpan = Math.Max(1.0, normalTop - hiddenTop);
            var slideProgress = Math.Clamp((_animTopOffsetDip - hiddenTop) / slideSpan, 0.0, 1.0);
            RootCanvas.Opacity = _isSlidingOut || Math.Abs(normalTop - _animTopOffsetDip) > 0.6
                ? Math.Clamp(Math.Pow(slideProgress, 0.72), 0.0, 1.0)
                : 1.0;

            SyncExpandCrossfadeVisuals();

            var settled =
                Math.Abs(_targetWidth - _animWidth) < 0.5 &&
                Math.Abs(_targetHeight - _animHeight) < 0.5 &&
                Math.Abs(_targetEarDip - _animEarDip) < 0.25 &&
                Math.Abs(_targetTopOffsetDip - _animTopOffsetDip) < 0.6;

            if (settled)
            {
                _animWidth = _targetWidth;
                _animHeight = _targetHeight;
                _animRadius = _targetRadius;
                _animEarDip = _targetEarDip;
                _animTopOffsetDip = _targetTopOffsetDip;
                var (settledHostW, settledHostH) = _enableSystemIntegration
                    ? ComputeFixedEnvelopeDip(settings)
                    : (_targetWidth, _targetHeight);
                _hostWidthDip = settledHostW;
                _hostHeightDip = settledHostH;
                _isGeometryAnimating = false;

                var settleScale = settings.ScalePercent / 100.0;
                CollapsedView.Visibility = _isExpanded ? Visibility.Collapsed : Visibility.Visible;
                CollapsedView.Opacity = _isExpanded ? 0.0 : 1.0;
                CollapsedViewScale.ScaleX = settleScale;
                CollapsedViewScale.ScaleY = settleScale;
                ExpandedView.Visibility = _isExpanded ? Visibility.Visible : Visibility.Collapsed;
                ExpandedView.Opacity = _isExpanded ? 1.0 : 0.0;
                ExpandedViewScale.ScaleX = settleScale;
                ExpandedViewScale.ScaleY = settleScale;

                if (_isSlidingOut)
                {
                    _isSlidingOut = false;
                    _isHidden = true;
                    RootCanvas.Opacity = 1.0;
                    var hwnd = IslandWindowInterop.GetHwnd(this);
                    var appWindow = IslandWindowInterop.GetAppWindow(this);
                    appWindow.Hide();
                    if (Win32Native.IsWindowVisible(hwnd))
                    {
                        Win32Native.ShowWindow(hwnd, Win32Native.SW_HIDE);
                    }
                    SyncRenderLoopState();
                    return;
                }

                RootCanvas.Opacity = 1.0;
            }

            ApplyCurrentGeometryToWindow();
        }

        if (ShouldRunPlaybackAnimation())
        {
            _playbackAnimSeconds += dt;
            if (!_isExpanded)
            {
                UpdateEqualizerAnimationFrame();
            }
            else if (_activeTab == IslandTab.Media)
            {
                UpdateTimelineUi();
            }
        }

        SyncRenderLoopState();
    }

    private void SyncImmediateWindowGeometry() => UpdateTargetGeometry(animate: false);

    private void ApplyCurrentGeometryToWindow()
    {
        if (_isHidden)
        {
            return;
        }

        var settings = _settingsService.Current;
        var isNotch = settings.Shape == IslandShape.Notch;
        var cornerRadius = isNotch
            ? new CornerRadius(0)
            : new CornerRadius(_animRadius);

        IslandShell.Width = _animWidth;
        IslandShell.Height = _animHeight;
        IslandShell.CornerRadius = cornerRadius;
        LiquidGlassRimImage.Width = _animWidth;
        LiquidGlassRimImage.Height = _animHeight;
        AccentAmbientArtLayer.CornerRadius = cornerRadius;
        AccentAmbientOverlay.CornerRadius = cornerRadius;

        if (isNotch)
        {
            NotchSurfacePath.Width = _animWidth;
            NotchSurfacePath.Height = _animHeight;
            _notchFillPath.Update((float)_animWidth, (float)_animHeight, (float)_animEarDip, (float)_animRadius);

            NotchStrokePath.Width = _animWidth;
            NotchStrokePath.Height = _animHeight;
            _notchStrokePath.Update((float)_animWidth, (float)_animHeight, (float)_animEarDip, (float)_animRadius, inset: 0.5f);
        }

        var border = IslandShell.BorderThickness;
        var innerW = Math.Max(1.0, _animWidth - border.Left - border.Right);
        var innerH = Math.Max(1.0, _animHeight - border.Top - border.Bottom);

        if (_collapsedContentWidthDip > 0 && _collapsedContentHeightDip > 0)
        {
            var scale = settings.ScalePercent / 100.0;
            CollapsedView.Width = _collapsedContentWidthDip;
            CollapsedView.Height = _collapsedContentHeightDip;
            CollapsedViewScale.ScaleX = scale;
            CollapsedViewScale.ScaleY = scale;
            Canvas.SetLeft(CollapsedView, (innerW - _collapsedContentWidthDip) * 0.5);
            Canvas.SetTop(CollapsedView, (innerH - _collapsedContentHeightDip) * 0.5);
        }

        if (_expandedContentWidthDip > 0 && _expandedContentHeightDip > 0)
        {
            ExpandedView.Width = _expandedContentWidthDip;
            ExpandedView.Height = _expandedContentHeightDip;
            Canvas.SetLeft(ExpandedView, (innerW - _expandedContentWidthDip) * 0.5);
            Canvas.SetTop(ExpandedView, 0.0);
        }

        IslandShellTranslate.Y = _enableSystemIntegration ? _animTopOffsetDip : 0.0;

        UpdateShellContentClip(
            (float)_animWidth,
            (float)_animHeight,
            (float)_animRadius,
            (float)_animEarDip,
            isNotch);

        var (hostPxW, hostPxH, radiusPx) = IslandWindowInterop.PositionTopCenter(
            this,
            _hostWidthDip,
            _hostHeightDip,
            settings.Shape,
            _animRadius,
            _enableSystemIntegration ? 0.0 : null);

        var dpiScale = _hostWidthDip > 1.0
            ? hostPxW / _hostWidthDip
            : (_animRadius > 0.1 ? radiusPx / _animRadius : 1.0);
        _lastDpiScale = dpiScale;
        var pillPxW = (float)(_animWidth * dpiScale);
        var pillPxH = (float)(_animHeight * dpiScale);
        var pillTopPx = _enableSystemIntegration ? (float)(_animTopOffsetDip * dpiScale) : 0f;
        var earPx = (float)(_animEarDip * dpiScale);
        _acrylicBackdrop.UpdateMaskGeometry(
            hostPxW,
            hostPxH,
            pillPxW,
            pillPxH,
            radiusPx,
            isNotch,
            pillTopPx,
            earPx);

        if (settings.Theme == IslandTheme.LiquidGlass)
        {
            RefreshGlassLensSurface(settings);
        }

        UpdateWindowHitTestRegion(dpiScale, hostPxW, hostPxH, pillPxW, pillPxH, pillTopPx);
    }

    private (double WidthDip, double HeightDip) ComputeBaseCollapsedContentSizeDip(
        IslandSettings settings,
        double collapsedWidthGrow,
        double collapsedHeightGrow,
        bool refreshIdleMetrics)
    {
        if (IsMediaActive || _screenRecorder.IsRecording)
        {
            var mediaPrivacyExtra = (IsMediaActive && settings.ShowPrivacyDots && _privacyStatus.AnyActive)
                ? (_measuredMediaPrivacyWidth > 0 ? _measuredMediaPrivacyWidth + 24 : 24)
                : 0;
            return (
                CollapsedMediaWidthDip * collapsedWidthGrow + mediaPrivacyExtra,
                CollapsedHeightDip * collapsedHeightGrow);
        }

        if (refreshIdleMetrics)
        {
            RefreshIdleClockMetrics();
        }

        var hasDots = settings.ShowPrivacyDots && _privacyStatus.AnyActive;
        var privacyExtra = hasDots ? (_measuredIdlePrivacyWidth > 0 ? _measuredIdlePrivacyWidth + 28 : 28) : 0;
        var baseIdleW = hasDots ? CollapsedIdlePrivacyWidthDip : CollapsedIdleWidthDip;
        var minMeasuredW = _measuredIdleTextWidth > 0 ? _measuredIdleTextWidth + 42 + privacyExtra : 0;
        var minMeasuredH = _measuredIdleTextHeight > 0 ? _measuredIdleTextHeight + 14 : 0;
        return (
            Math.Max(baseIdleW * Math.Max(1.0, _currentFontScale), minMeasuredW),
            Math.Max(CollapsedIdleHeightDip * collapsedHeightGrow, minMeasuredH));
    }

    private double ComputeNotchTopTriggerWidthDip(IslandSettings settings)
    {
        var scale = settings.ScalePercent / 100.0;
        var fontExtra = Math.Max(0.0, _currentFontScale - 1.0);
        var collapsedWidthGrow = 1.0 + fontExtra * 0.55;
        var collapsedHeightGrow = 1.0 + fontExtra * 0.45;
        var (baseContentW, _) = ComputeBaseCollapsedContentSizeDip(
            settings,
            collapsedWidthGrow,
            collapsedHeightGrow,
            refreshIdleMetrics: false);
        return baseContentW * scale + GetNotchEarDip(settings) * 2.0;
    }

    private (double WidthDip, double HeightDip) ComputeFixedEnvelopeDip(IslandSettings settings)
    {
        var scale = settings.ScalePercent / 100.0;
        var fontExtra = Math.Max(0.0, _currentFontScale - 1.0);
        var collapsedWidthGrow = 1.0 + fontExtra * 0.55;
        var expandedWidthGrow = 1.0 + fontExtra * 0.45;
        var expandedHeightGrow = 1.0 + fontExtra * 0.42;

        var notchEarAllowance = NotchShapeGeometry.DefaultEarDip * 2.0 * scale;
        var maxPillW = Math.Max(
            Math.Max(_expandedContentWidthDip, ExpandedWidthDip * expandedWidthGrow),
            Math.Max(CollapsedNotificationWidthDip * collapsedWidthGrow, _measuredIdleTextWidth + 48)) * scale + notchEarAllowance;
        var maxStageH = Math.Ceiling(
            Math.Max(_expandedContentHeightDip * scale, ExpandedLyricsHeightDip * expandedHeightGrow * scale));
        var normalTop = GetNormalTopOffsetDip(settings);

        var envW = Math.Ceiling((maxPillW + 24.0) * 0.5) * 2.0;
        var envH = Math.Ceiling(normalTop + maxStageH + 24.0);
        return (envW, envH);
    }

    private void SyncExpandCrossfadeVisuals()
    {
        var scale = _settingsService.Current.ScalePercent / 100.0;
        CollapsedViewScale.ScaleX = scale;
        CollapsedViewScale.ScaleY = scale;

        if (CollapsedView.Visibility != Visibility.Visible)
        {
            ExpandedView.Opacity = 1.0;
            ExpandedViewScale.ScaleX = scale;
            ExpandedViewScale.ScaleY = scale;
            return;
        }

        var heightSpan = Math.Max(1.0, _expandedStageHeight - CollapsedHeightDip * scale);
        var expandProgress = Math.Clamp((_animHeight - CollapsedHeightDip * scale) / heightSpan, 0.0, 1.0);
        CollapsedView.Opacity = Math.Clamp(1.0 - expandProgress * 2.8, 0.0, 1.0);

        var expandedFade = Math.Clamp((expandProgress - 0.14) / 0.72, 0.0, 1.0);
        ExpandedView.Opacity = expandedFade;
        var contentScale = scale * (0.92 + (0.08 * expandedFade));
        ExpandedViewScale.ScaleX = contentScale;
        ExpandedViewScale.ScaleY = contentScale;
    }

    private bool TryGetVisiblePillScreenRect(IntPtr hwnd, out Win32Native.RECT pillRect)
    {
        pillRect = default;
        if (!Win32Native.GetWindowRect(hwnd, out var winRect))
        {
            return false;
        }

        var dpi = Win32Native.GetDpiForWindow(hwnd);
        var dpiScale = dpi > 0 ? dpi / 96.0 : 1.0;
        var pillW = (int)Math.Ceiling(_animWidth * dpiScale);
        var pillH = (int)Math.Ceiling(_animHeight * dpiScale);
        var left = winRect.Left + ((winRect.Right - winRect.Left) - pillW) / 2;
        var top = winRect.Top + (int)Math.Round(_animTopOffsetDip * dpiScale);
        pillRect = new Win32Native.RECT
        {
            Left = left,
            Top = top,
            Right = left + pillW,
            Bottom = top + pillH
        };
        return true;
    }

    private void UpdateWindowHitTestRegion(
        double dpiScale,
        float hostPxW,
        float hostPxH,
        float pillPxW,
        float pillPxH,
        float pillTopPx)
    {
        if (!_enableSystemIntegration)
        {
            return;
        }

        var hwnd = IslandWindowInterop.GetHwnd(this);
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        if (_isGeometryAnimating || _isHidden || _isSlidingOut)
        {
            if (!_lastRgnIsFull)
            {
                _lastRgnIsFull = true;
                Win32Native.SetWindowRgn(hwnd, IntPtr.Zero, false);
            }
            return;
        }

        var padPx = Math.Max(6, (int)Math.Ceiling(6.0 * dpiScale));
        var maxW = Math.Max(1, (int)Math.Ceiling(hostPxW));
        var maxH = Math.Max(1, (int)Math.Ceiling(hostPxH));
        var pillW = Math.Max(1, (int)Math.Ceiling(pillPxW));
        var pillH = Math.Max(1, (int)Math.Ceiling(pillPxH));
        var left = Math.Clamp((maxW - pillW) / 2 - padPx, 0, maxW - 1);
        var top = Math.Clamp((int)Math.Floor(pillTopPx) - padPx, 0, maxH - 1);
        var right = Math.Clamp(left + pillW + padPx * 2, left + 1, maxW);
        var bottom = Math.Clamp((int)Math.Ceiling(pillTopPx) + pillH + padPx, top + 1, maxH);

        if (!_lastRgnIsFull &&
            _lastRgnRect.Left == left &&
            _lastRgnRect.Top == top &&
            _lastRgnRect.Right == right &&
            _lastRgnRect.Bottom == bottom)
        {
            return;
        }

        var rgn = Win32Native.CreateRectRgn(left, top, right, bottom);
        if (rgn != IntPtr.Zero)
        {
            if (Win32Native.SetWindowRgn(hwnd, rgn, false) != 0)
            {
                _lastRgnIsFull = false;
                _lastRgnRect = new Win32Native.RECT { Left = left, Top = top, Right = right, Bottom = bottom };
            }
            else
            {
                Win32Native.DeleteObject(rgn);
            }
        }
    }

    private void UpdateShellContentClip(float width, float height, float radius, float earDip, bool isNotch)
    {
        try
        {
            if (_shellClip is null || _shellClipGeom is null || _shellPathClipGeom is null)
            {
                var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(ShellContentHost);
                var compositor = visual.Compositor;
                _shellClipGeom ??= compositor.CreateRoundedRectangleGeometry();
                _shellPathClipGeom ??= compositor.CreatePathGeometry();
                _shellClip ??= compositor.CreateGeometricClip(_shellClipGeom);
                visual.Clip = _shellClip;
            }

            var w = Math.Max(1f, width);
            var h = Math.Max(1f, height);
            var r = Math.Clamp(radius, 1f, Math.Min(w, h) * 0.5f);
            var clampedEar = isNotch ? Math.Max(2f, earDip) : 0f;

            if (_lastClipIsNotch == isNotch &&
                Math.Abs(_lastClipWidth - w) < 0.05f &&
                Math.Abs(_lastClipHeight - h) < 0.05f &&
                Math.Abs(_lastClipRadius - r) < 0.05f &&
                Math.Abs(_lastClipEarDip - clampedEar) < 0.05f)
            {
                return;
            }

            if (isNotch)
            {
                if (_shellClipDevice is null || _shellClipDevice.IsDeviceLost())
                {
                    _shellClipDevice = Microsoft.Graphics.Canvas.CanvasDevice.GetSharedDevice();
                }

                var nextGeom = NotchShapeGeometry.CreateFillGeometry(_shellClipDevice, w, h, clampedEar, r);
                _shellPathClipGeom.Path = new Microsoft.UI.Composition.CompositionPath(nextGeom);
                _shellClip.Geometry = _shellPathClipGeom;
                _retiredShellClipGeom?.Dispose();
                _retiredShellClipGeom = _activeShellClipGeom;
                _activeShellClipGeom = nextGeom;
            }
            else
            {
                _shellClipGeom.Offset = System.Numerics.Vector2.Zero;
                _shellClipGeom.Size = new System.Numerics.Vector2(w, h);
                _shellClipGeom.CornerRadius = new System.Numerics.Vector2(r, r);
                _shellClip.Geometry = _shellClipGeom;
            }

            _lastClipWidth = w;
            _lastClipHeight = h;
            _lastClipRadius = r;
            _lastClipEarDip = clampedEar;
            _lastClipIsNotch = isNotch;
        }
        catch
        {
            _shellClipDevice = null;
        }
    }

    // ===================== POINTER & BUTTON HANDLERS =====================

    private void RootCanvas_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (_isHidden)
        {
            return;
        }

        _isPointerInside = true;
        _hoverCloseTimer?.Stop();

        var settings = _settingsService.Current;
        if (!settings.ExpandOnHover || _isExpanded || _isHidden)
        {
            return;
        }

        if (_hoverOpenTimer is not null)
        {
            _hoverOpenTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(10, settings.HoverOpenDelayMs));
            _hoverOpenTimer.Start();
        }
    }

    private void RootCanvas_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isPointerInside = false;
        _hoverOpenTimer?.Stop();

        if (!_isExpanded || _isPinnedOpen)
        {
            return;
        }

        var settings = _settingsService.Current;
        if (_hoverCloseTimer is not null)
        {
            _hoverCloseTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(120, settings.HoverCloseDelayMs));
            _hoverCloseTimer.Start();
        }
    }

    private void IslandShell_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_isExpanded)
        {
            if (_activeNotification is not null)
            {
                SelectTab(IslandTab.Notifications);
            }
            SetExpanded(true);
        }
    }

    private void TabMediaButton_Click(object sender, RoutedEventArgs e) => SelectTab(IslandTab.Media);
    private void TabClipboardButton_Click(object sender, RoutedEventArgs e) => SelectTab(IslandTab.Clipboard);
    private void TabControlsButton_Click(object sender, RoutedEventArgs e) => SelectTab(IslandTab.Controls);
    private void TabCallsButton_Click(object sender, RoutedEventArgs e) => SelectTab(IslandTab.Calls);
    private void TabNotificationsButton_Click(object sender, RoutedEventArgs e) => SelectTab(IslandTab.Notifications);
    private void TabToolsButton_Click(object sender, RoutedEventArgs e) => SelectTab(IslandTab.Tools);

    private async void PlayPauseButton_Click(object sender, RoutedEventArgs e) =>
        await _mediaService.TogglePlayPauseAsync();

    private async void NextButton_Click(object sender, RoutedEventArgs e) =>
        await _mediaService.NextAsync();

    private async void PrevButton_Click(object sender, RoutedEventArgs e) =>
        await _mediaService.PreviousAsync();

    private void LyricsToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _isLyricsOpen = !_isLyricsOpen;
        LyricsDrawer.Visibility = _isLyricsOpen ? Visibility.Visible : Visibility.Collapsed;
        UpdateThemeIcons(_settingsService.Current);
        UpdateTargetGeometry(animate: true);

        if (_isLyricsOpen && _currentTrack.HasTrack)
        {
            _ = FetchLyricsForCurrentTrackAsync();
        }
    }

    private void ShapeToggleButton_Click(object sender, RoutedEventArgs e) =>
        _settingsService.Update(s =>
            s.Shape = s.Shape == IslandShape.Island ? IslandShape.Notch : IslandShape.Island);

    private void ThemeToggleButton_Click(object sender, RoutedEventArgs e) =>
        _settingsService.Update(s =>
            s.Theme = s.Theme == IslandTheme.LiquidGlass ? IslandTheme.PureBlack : IslandTheme.LiquidGlass);

    private void PinToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _isPinnedOpen = !_isPinnedOpen;
        UpdateThemeIcons(_settingsService.Current);
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => OpenSettingsWindow();

    private void SpeakerMuteButton_Click(object sender, RoutedEventArgs e)
    {
        var muted = _coreAudioService.ToggleSpeakerMute();
        var (pct, _) = _coreAudioService.GetSpeakerState();
        UpdateSpeakerUi(pct, muted);
    }

    private void BrightnessCapsule_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _isDraggingBrightnessCapsule = true;
        BrightnessCapsule.CapturePointer(e.Pointer);
        ApplyBrightnessFromPointer(e.GetCurrentPoint(BrightnessCapsule).Position.Y);
        e.Handled = true;
    }

    private void BrightnessCapsule_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingBrightnessCapsule) return;
        ApplyBrightnessFromPointer(e.GetCurrentPoint(BrightnessCapsule).Position.Y);
        e.Handled = true;
    }

    private void BrightnessCapsule_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingBrightnessCapsule) return;
        _isDraggingBrightnessCapsule = false;
        BrightnessCapsule.ReleasePointerCaptures();
        e.Handled = true;
    }

    private void BrightnessCapsule_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var delta = e.GetCurrentPoint(BrightnessCapsule).Properties.MouseWheelDelta;
        var next = Math.Clamp(_currentBrightnessPct + (delta > 0 ? 5 : -5), 0, 100);
        UpdateBrightnessUi(next, _brightnessSupported);
        _brightnessService.SetBrightnessPercent(next);
        e.Handled = true;
    }

    private void ApplyBrightnessFromPointer(double y)
    {
        var fallbackH = _quickCapsuleHeightDip > 1 ? _quickCapsuleHeightDip : QuickCapsuleDefaultHeightDip;
        var height = BrightnessCapsule.ActualHeight > 1 ? BrightnessCapsule.ActualHeight : fallbackH;
        var pct = Math.Clamp((int)Math.Round((1.0 - (y / height)) * 100.0), 0, 100);
        UpdateBrightnessUi(pct, _brightnessSupported);
        _brightnessService.SetBrightnessPercent(pct);
    }

    private void VolumeCapsule_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _isDraggingVolumeCapsule = true;
        VolumeCapsule.CapturePointer(e.Pointer);
        ApplyVolumeFromPointer(e.GetCurrentPoint(VolumeCapsule).Position.Y);
        e.Handled = true;
    }

    private void VolumeCapsule_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingVolumeCapsule) return;
        ApplyVolumeFromPointer(e.GetCurrentPoint(VolumeCapsule).Position.Y);
        e.Handled = true;
    }

    private void VolumeCapsule_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingVolumeCapsule) return;
        _isDraggingVolumeCapsule = false;
        VolumeCapsule.ReleasePointerCaptures();
        e.Handled = true;
    }

    private void VolumeCapsule_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var delta = e.GetCurrentPoint(VolumeCapsule).Properties.MouseWheelDelta;
        var (cur, _) = _coreAudioService.GetSpeakerState();
        var next = Math.Clamp(cur + (delta > 0 ? 4 : -4), 0, 100);
        _coreAudioService.SetSpeakerVolume(next);
        UpdateSpeakerUi(next, isMuted: next == 0);
        e.Handled = true;
    }

    private void ApplyVolumeFromPointer(double y)
    {
        var fallbackH = _quickCapsuleHeightDip > 1 ? _quickCapsuleHeightDip : QuickCapsuleDefaultHeightDip;
        var height = VolumeCapsule.ActualHeight > 1 ? VolumeCapsule.ActualHeight : fallbackH;
        var pct = Math.Clamp((int)Math.Round((1.0 - (y / height)) * 100.0), 0, 100);
        _coreAudioService.SetSpeakerVolume(pct);
        UpdateSpeakerUi(pct, isMuted: pct == 0);
    }

    private void MediaVolumeTrack_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _isDraggingMediaVolume = true;
        MediaVolumeTrack.CapturePointer(e.Pointer);
        ApplyVolumeFromHorizontalPointer(e.GetCurrentPoint(MediaVolumeTrack).Position.X);
        e.Handled = true;
    }

    private void MediaVolumeTrack_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingMediaVolume) return;
        ApplyVolumeFromHorizontalPointer(e.GetCurrentPoint(MediaVolumeTrack).Position.X);
        e.Handled = true;
    }

    private void MediaVolumeTrack_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingMediaVolume) return;
        _isDraggingMediaVolume = false;
        MediaVolumeTrack.ReleasePointerCaptures();
        e.Handled = true;
    }

    private void ApplyVolumeFromHorizontalPointer(double x)
    {
        var width = MediaVolumeTrack.ActualWidth > 1 ? MediaVolumeTrack.ActualWidth : 116.0;
        var pct = Math.Clamp((int)Math.Round(x / width * 100.0), 0, 100);
        _coreAudioService.SetSpeakerVolume(pct);
        UpdateSpeakerUi(pct, isMuted: pct == 0);
    }

    private async void WifiTileButton_Click(object sender, RoutedEventArgs e) =>
        await _quickControls.ToggleWifiAsync();

    private async void BluetoothTileButton_Click(object sender, RoutedEventArgs e) =>
        await _quickControls.ToggleBluetoothAsync();

    private void NightLightTileButton_Click(object sender, RoutedEventArgs e) =>
        _quickControls.ToggleNightLight();

    private void FocusTileButton_Click(object sender, RoutedEventArgs e) =>
        _settingsService.Update(s => s.ShowSystemNotifications = !s.ShowSystemNotifications);

    private void PowerOrWallpaperTileButton_Click(object sender, RoutedEventArgs e)
    {
        if (_hasSystemBattery)
        {
            _ = _quickControls.SetPowerPreset(_quickControls.ActivePowerPreset == PowerProfilePreset.Battery
                ? PowerProfilePreset.Balanced
                : PowerProfilePreset.Battery);
            return;
        }

        var current = _settingsService.Current;
        if (string.IsNullOrWhiteSpace(current.VideoWallpaperPath) || !File.Exists(current.VideoWallpaperPath))
        {
            OpenSettingsWindow();
            return;
        }

        _settingsService.Update(s => s.EnableVideoWallpaper = !s.EnableVideoWallpaper);
    }

    private void PowerBatteryButton_Click(object sender, RoutedEventArgs e) =>
        _quickControls.SetPowerPreset(PowerProfilePreset.Battery);

    private void PowerBalancedButton_Click(object sender, RoutedEventArgs e) =>
        _quickControls.SetPowerPreset(PowerProfilePreset.Balanced);

    private void PowerPerformanceButton_Click(object sender, RoutedEventArgs e) =>
        _quickControls.SetPowerPreset(PowerProfilePreset.Performance);

    private void GlobalMicMuteButton_Click(object sender, RoutedEventArgs e) => ToggleGlobalMicWithFlyout();

    private void MicLevelSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_isUpdatingControlsUi) return;
        var pct = (int)Math.Round(e.NewValue);
        MicLevelPercentText.Text = $"{pct}%";
        _coreAudioService.SetMicVolume(pct);
    }

    private async void CameraMirrorToggleButton_Click(object sender, RoutedEventArgs e) =>
        await ToggleCameraMirrorAsync();

    private void OpenSettingsWindow()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_settingsService, _hotkeyManager, _clipboardStore);
            _settingsWindow.Closed += (_, _) =>
            {
                _settingsWindow = null;
                EvaluateAutoVisibility();
            };
        }
        EvaluateAutoVisibility();
        _settingsWindow.Activate();
        Win32Native.SetForegroundWindow(IslandWindowInterop.GetHwnd(_settingsWindow));
    }

    private void InitializeWaveformBars()
    {
        WaveformCanvas.Children.Clear();
        _waveformBars.Clear();
        _waveformScales.Clear();

        for (var i = 0; i < WaveformBarCount; i++)
        {
            var scale = new ScaleTransform { ScaleX = 1.0, ScaleY = 0.18 };
            var bar = new Border
            {
                Width = 2.6,
                Height = 22.0,
                CornerRadius = new CornerRadius(1.3),
                Background = _waveformIdleBrush,
                RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
                RenderTransform = scale
            };
            Canvas.SetTop(bar, 1.0);
            WaveformCanvas.Children.Add(bar);
            _waveformBars.Add(bar);
            _waveformScales.Add(scale);
        }

        LayoutWaveformBars(404.0);
        RebuildWaveformWeights(string.Empty);
        UpdateWaveformBars(0.0, animatePulse: false);
    }

    private void WaveformCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width > 10)
        {
            LayoutWaveformBars(e.NewSize.Width);
        }
    }

    private void LayoutWaveformBars(double width)
    {
        if (_waveformBars.Count < 2 || Math.Abs(width - _lastWaveformLayoutWidth) < 0.5)
        {
            return;
        }

        _lastWaveformLayoutWidth = width;
        const double barWidth = 2.6;
        var span = Math.Max(barWidth, width - barWidth);
        var step = span / (_waveformBars.Count - 1);
        for (var i = 0; i < _waveformBars.Count; i++)
        {
            Canvas.SetLeft(_waveformBars[i], i * step);
        }
    }

    private void RebuildWaveformWeights(string seedKey)
    {
        _waveformSeedKey = seedKey;
        if (string.IsNullOrEmpty(seedKey))
        {
            for (var i = 0; i < WaveformBarCount; i++)
            {
                _waveformWeights[i] = 0.16;
            }
            return;
        }

        uint hash = 2166136261;
        foreach (var ch in seedKey)
        {
            hash ^= ch;
            hash *= 16777619;
        }

        var p1 = (hash & 0xFF) / 40.0;
        var p2 = ((hash >> 8) & 0xFF) / 36.0;
        var p3 = ((hash >> 16) & 0xFF) / 28.0;

        for (var i = 0; i < WaveformBarCount; i++)
        {
            var t = i / (double)(WaveformBarCount - 1);
            var env = Math.Sin(Math.PI * Math.Pow(t, 0.85));
            var introFade = t < 0.08 ? 0.35 + (t / 0.08) * 0.65 : 1.0;
            var outroFade = t > 0.72 ? Math.Max(0.14, 1.0 - ((t - 0.72) / 0.28) * 0.84) : 1.0;

            var macro = 0.50 + 0.26 * Math.Sin(t * 14.0 + p1) + 0.18 * Math.Cos(t * 27.0 + p2);
            var beat = 0.72 + 0.28 * Math.Abs(Math.Sin(t * 62.0 + p3 + (i % 3) * 0.55));
            var raw = (0.20 + macro * beat * 0.82 * env) * introFade * outroFade;
            _waveformWeights[i] = Math.Clamp(raw, 0.12, 1.0);
        }
    }

    private void UpdateWaveformBars(double progress, bool animatePulse)
    {
        if (_waveformBars.Count == 0)
        {
            return;
        }

        if (WaveformCanvas.ActualWidth > 10)
        {
            LayoutWaveformBars(WaveformCanvas.ActualWidth);
        }

        var clamped = Math.Clamp(progress, 0.0, 1.0);
        var activeIdx = clamped <= 0.002 ? -1 : (int)Math.Floor(clamped * (WaveformBarCount - 1));

        for (var i = 0; i < _waveformBars.Count; i++)
        {
            var bar = _waveformBars[i];
            var weight = IsMediaActive ? _waveformWeights[i] : 0.14;
            if (animatePulse && IsMediaActive && i <= activeIdx + 2)
            {
                var wave = 0.13 * Math.Sin((_playbackAnimSeconds * 6.0) - (i * 0.42)) +
                           0.07 * Math.Cos((_playbackAnimSeconds * 3.7) + (i * 0.24));
                weight = Math.Clamp(weight + wave, 0.14, 1.0);
            }

            _waveformScales[i].ScaleY = Math.Clamp(0.14 + weight * 0.86, 0.14, 1.0);
            var targetBrush = !IsMediaActive
                ? _waveformIdleBrush
                : (i <= activeIdx
                    ? _waveformPlayedBrush
                    : (i <= activeIdx + 3 ? _waveformTrailingBrush : _waveformUnplayedBrush));

            if (!ReferenceEquals(bar.Background, targetBrush))
            {
                bar.Background = targetBrush;
            }
        }
    }

    private void WaveformContainer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_currentTrack.HasTrack || _currentTrack.Duration <= TimeSpan.Zero)
        {
            return;
        }

        _isUserScrubbing = true;
        WaveformContainer.CapturePointer(e.Pointer);
        ApplyScrubFromPointer(e.GetCurrentPoint(WaveformContainer).Position.X);
        e.Handled = true;
    }

    private void WaveformContainer_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isUserScrubbing)
        {
            return;
        }

        ApplyScrubFromPointer(e.GetCurrentPoint(WaveformContainer).Position.X);
        e.Handled = true;
    }

    private async void WaveformContainer_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isUserScrubbing)
        {
            return;
        }

        _isUserScrubbing = false;
        WaveformContainer.ReleasePointerCaptures();
        if (_currentTrack.Duration > TimeSpan.Zero)
        {
            await _mediaService.SeekAsync(TimeSpan.FromSeconds(_scrubFraction * _currentTrack.Duration.TotalSeconds));
        }
        e.Handled = true;
    }

    private void ApplyScrubFromPointer(double x)
    {
        var width = WaveformContainer.ActualWidth > 1 ? WaveformContainer.ActualWidth : 404.0;
        _scrubFraction = Math.Clamp(x / width, 0.0, 1.0);
        UpdateTimelineUi();
    }

    private static Color LiftVibrantAccent(RgbColor rgb)
    {
        var lum = (0.299 * rgb.R + 0.587 * rgb.G + 0.114 * rgb.B) / 255.0;
        if (lum >= 0.54)
        {
            return Color.FromArgb(255, rgb.R, rgb.G, rgb.B);
        }

        var lift = Math.Clamp((0.58 - lum) * 1.15, 0.12, 0.55);
        return Color.FromArgb(
            255,
            (byte)Math.Clamp(rgb.R + (255 - rgb.R) * lift, 0, 255),
            (byte)Math.Clamp(rgb.G + (255 - rgb.G) * lift * 0.88, 0, 255),
            (byte)Math.Clamp(rgb.B + (255 - rgb.B) * lift * 0.92, 0, 255));
    }

    private static Color TintMutedArtist(Color vibrantAccent) => Color.FromArgb(
        232,
        (byte)Math.Clamp((vibrantAccent.R * 0.55) + (255 * 0.45), 0, 255),
        (byte)Math.Clamp((vibrantAccent.G * 0.55) + (255 * 0.45), 0, 255),
        (byte)Math.Clamp((vibrantAccent.B * 0.55) + (255 * 0.45), 0, 255));

    private void LyricsScrollViewer_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (e.IsIntermediate)
        {
            _manualLyricsScrollUntil = DateTimeOffset.UtcNow.AddSeconds(3.5);
        }
    }

    private void ExitApplication()
    {
        _settingsWindow?.Close();
        Close();
        Application.Current.Exit();
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        if (_isRenderLoopAttached)
        {
            CompositionTarget.Rendering -= OnCompositionRendering;
            _isRenderLoopAttached = false;
        }
        _isGeometryAnimating = false;

        _hoverOpenTimer?.Stop();
        _hoverCloseTimer?.Stop();
        _tickTimer?.Stop();
        _toastTimer?.Stop();
        _flyoutTimer?.Stop();
        _notificationTimer?.Stop();
        _privacyPollTimer?.Stop();
        _visibilityPollTimer?.Stop();
        _toastSuppressSweepTimer?.Stop();

        _lyricsCts?.Cancel();
        _lyricsCts?.Dispose();

        _settingsService.SettingsChanged -= OnSettingsChanged;
        _mediaService.TrackChanged -= OnMediaTrackChanged;
        _clipboardStore.Changed -= OnClipboardStoreChanged;
        _clipboardMonitor.Dispose();
        _clipboardStore.Flush();
        ClipboardItemsPanel.Children.Clear();
        foreach (var slot in _clipboardCardCache.Values)
        {
            DisposeClipboardCardSlot(slot);
        }
        _clipboardCardCache.Clear();
        _clipboardThumbnailCache.Clear();
        _clipboardThumbnailLru.Clear();
        _coreAudioService.SpeakerVolumeChanged -= OnSpeakerVolumeChanged;
        _coreAudioService.MicMuteChanged -= OnMicMuteChanged;
        _brightnessService.ExternalBrightnessChanged -= OnExternalBrightnessChanged;
        _batteryService.StatusChanged -= OnBatteryStatusChanged;
        _privacyService.PrivacyChanged -= OnPrivacyStatusChanged;
        _notificationService.NotificationReceived -= OnNotificationReceived;
        _notificationService.HistoryChanged -= OnNotificationsHistoryChanged;
        _notificationService.DatabaseActivityDetected -= OnNotificationDatabaseActivity;
        _overlaySuppressor.ExternalNotificationOverlayDetected -= OnExternalNotificationOverlayDetected;
        _statusBoard.Changed -= OnStatusBoardChanged;
        _statusBoard.ItemUpserted -= OnStatusBoardItemUpserted;
        _screenRecorder.ElapsedUpdated -= OnRecordingElapsedUpdated;
        _quickControls.StateChanged -= OnQuickControlsStateChanged;

        _ = _cameraMirror.DisposeAsync();
        _quickControls.Dispose();
        _wallpaperWindow?.Close();
        _wallpaperWindow = null;
        _screenRecorder.Dispose();
        _agentMonitor.Dispose();
        _localServer.Dispose();
        _overlaySuppressor.Dispose();
        _externalNotificationService.Dispose();
        _notificationService.Dispose();
        _glassLensRenderer.Dispose();
        _retiredShellClipGeom?.Dispose();
        _retiredShellClipGeom = null;
        _activeShellClipGeom?.Dispose();
        _activeShellClipGeom = null;
        _shellClipDevice = null;
        _volumeKeyHook.Dispose();
        _brightnessService.Dispose();
        _coreAudioService.Dispose();
        _trayManager?.Dispose();
        _hotkeyManager?.Dispose();
        _privacyService.Dispose();
        _mediaService.Dispose();
    }

    private void SyncWallpaperState(IslandSettings settings)
    {
        if (!_enableSystemIntegration)
        {
            return;
        }

        if (!settings.EnableVideoWallpaper ||
            string.IsNullOrWhiteSpace(settings.VideoWallpaperPath) ||
            !File.Exists(settings.VideoWallpaperPath))
        {
            if (_wallpaperWindow is not null)
            {
                _wallpaperWindow.Close();
                _wallpaperWindow = null;
            }
            return;
        }

        var hwnd = IslandWindowInterop.GetHwnd(this);
        DesktopVisibilityDetector.InspectMonitorVisibility(hwnd, out _, out var isWallpaperOccluded);
        _wallpaperWindow ??= new WallpaperWindow(hwnd);
        _wallpaperWindow.ApplySettingsAndPlay(
            settings.VideoWallpaperPath,
            settings.MuteVideoWallpaper,
            shouldPlay: !isWallpaperOccluded,
            settings.WallpaperGrayscale,
            settings.WallpaperSaturationPercent,
            settings.WallpaperRedPercent,
            settings.WallpaperGreenPercent,
            settings.WallpaperBluePercent,
            settings.WallpaperHueDegrees,
            settings.WallpaperBrightnessPercent,
            settings.WallpaperContrastPercent);
    }

    private static string FormatTime(TimeSpan time) =>
        time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:D2}:{time.Seconds:D2}"
            : $"{(int)time.TotalMinutes}:{time.Seconds:D2}";

    private static string FormatRelativeTime(DateTimeOffset timestamp)
    {
        var diff = DateTimeOffset.UtcNow - timestamp;
        if (diff.TotalSeconds < 45) return "now";
        if (diff.TotalMinutes < 60) return $"{(int)diff.TotalMinutes}m";
        if (diff.TotalHours < 24) return $"{(int)diff.TotalHours}h";
        return $"{(int)diff.TotalDays}d";
    }

    private sealed class ClipboardCardSlot
    {
        public ClipboardCardSlot(
            ClipboardEntry entry,
            Button cardButton,
            Grid cardGrid,
            Grid headerBar,
            FontIcon typeIcon,
            TextBlock typeText,
            TextBlock timeText,
            Button pinButton,
            FontIcon pinIcon,
            Image? previewImage,
            TextBlock? footerLabelBlock,
            List<(TextBlock TextBlock, double BaseFontSize)> typographyTargets,
            string lastTimeText,
            string? lastFooterLabel)
        {
            Entry = entry;
            CardButton = cardButton;
            CardGrid = cardGrid;
            HeaderBar = headerBar;
            TypeIcon = typeIcon;
            TypeText = typeText;
            TimeText = timeText;
            PinButton = pinButton;
            PinIcon = pinIcon;
            PreviewImage = previewImage;
            FooterLabelBlock = footerLabelBlock;
            TypographyTargets = typographyTargets;
            LastTimeText = lastTimeText;
            LastFooterLabel = lastFooterLabel;
        }

        public ClipboardEntry Entry { get; set; }
        public Button CardButton { get; }
        public Grid CardGrid { get; }
        public Grid HeaderBar { get; }
        public FontIcon TypeIcon { get; }
        public TextBlock TypeText { get; }
        public TextBlock TimeText { get; }
        public Button PinButton { get; }
        public FontIcon PinIcon { get; }
        public Image? PreviewImage { get; }
        public TextBlock? FooterLabelBlock { get; }
        public List<(TextBlock TextBlock, double BaseFontSize)> TypographyTargets { get; }
        public string LastTimeText { get; set; }
        public string? LastFooterLabel { get; set; }
        public bool IsDisposed { get; set; }
    }

    private sealed record LyricButtonEntry(Button Button, TextBlock Text, Border Indicator);
}
