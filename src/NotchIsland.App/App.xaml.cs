using Microsoft.UI.Xaml;
using NotchIsland.App.Services;
using NotchIsland.App.Views;
using NotchIsland.Core.Services;

namespace NotchIsland.App;

public partial class App : Application
{
    private readonly string? _previewOutDir;
    private SettingsService? _settingsService;
    private SmtcMediaService? _mediaService;
    private LrclibClient? _lrclibClient;
    private ClipboardHistoryStore? _clipboardStore;
    private CoreAudioService? _coreAudioService;
    private BrightnessService? _brightnessService;
    private BatteryMonitorService? _batteryService;
    private PrivacyMonitorService? _privacyService;
    private IslandWindow? _islandWindow;

    public App(string? previewOutDir = null)
    {
        _previewOutDir = previewOutDir;
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (!string.IsNullOrWhiteSpace(_previewOutDir))
        {
            var tempSettingsPath = Path.Combine(Path.GetTempPath(), $"NotchIslandPreview_{Guid.NewGuid():N}.json");
            var tempClipPath = Path.Combine(Path.GetTempPath(), $"NotchIslandClipPreview_{Guid.NewGuid():N}.dat");
            _settingsService = new SettingsService(tempSettingsPath);
            _mediaService = new SmtcMediaService();
            _lrclibClient = new LrclibClient();
            _clipboardStore = new ClipboardHistoryStore(tempClipPath);
            _coreAudioService = new CoreAudioService();
            _brightnessService = new BrightnessService();
            _batteryService = new BatteryMonitorService();
            _privacyService = new PrivacyMonitorService(_coreAudioService, enableScreenshotWatcher: false);

            _islandWindow = new IslandWindow(
                _settingsService,
                _mediaService,
                _lrclibClient,
                _clipboardStore,
                _coreAudioService,
                _brightnessService,
                _batteryService,
                _privacyService,
                enableSystemIntegration: false);
            _islandWindow.Activate();
            _ = PreviewRenderer.RenderAllAsync(
                _islandWindow,
                _settingsService,
                _clipboardStore,
                _previewOutDir,
                tempSettingsPath,
                tempClipPath);
            return;
        }

        _settingsService = new SettingsService();
        _mediaService = new SmtcMediaService();
        _lrclibClient = new LrclibClient();
        _clipboardStore = new ClipboardHistoryStore(persistDebounce: TimeSpan.FromMilliseconds(350));
        _coreAudioService = new CoreAudioService();
        _brightnessService = new BrightnessService();
        _batteryService = new BatteryMonitorService();
        _privacyService = new PrivacyMonitorService(_coreAudioService, enableScreenshotWatcher: true);

        _islandWindow = new IslandWindow(
            _settingsService,
            _mediaService,
            _lrclibClient,
            _clipboardStore,
            _coreAudioService,
            _brightnessService,
            _batteryService,
            _privacyService);
        _islandWindow.Activate();
    }

    private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DynamicNotifier");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "crash.log"),
                $"[{DateTimeOffset.Now:O}] {e.Exception}{Environment.NewLine}");
        }
        catch
        {
        }
    }
}
