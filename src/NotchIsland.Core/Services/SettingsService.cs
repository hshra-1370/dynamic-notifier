using System.Text.Json;
using NotchIsland.Core.Models;

namespace NotchIsland.Core.Services;

/// <summary>
/// Loads, saves, and broadcasts updates to <see cref="IslandSettings"/> on disk.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly object _gate = new();
    private readonly string _settingsPath;
    private IslandSettings _current;

    public SettingsService(string? settingsFilePath = null)
    {
        _settingsPath = settingsFilePath ?? GetDefaultPath();
        _current = LoadFromDisk();
    }

    public event EventHandler<IslandSettings>? SettingsChanged;

    public string SettingsPath => _settingsPath;

    public IslandSettings Current
    {
        get
        {
            lock (_gate)
            {
                return _current.Clone();
            }
        }
    }

    public void Update(Action<IslandSettings> mutator)
    {
        ArgumentNullException.ThrowIfNull(mutator);

        IslandSettings snapshot;
        lock (_gate)
        {
            var next = _current.Clone();
            mutator(next);
            EnsureDefaults(next);
            _current = next;
            SaveToDisk(next);
            snapshot = next.Clone();
        }

        SettingsChanged?.Invoke(this, snapshot);
    }

    public void Replace(IslandSettings updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        IslandSettings snapshot;
        lock (_gate)
        {
            var next = updated.Clone();
            EnsureDefaults(next);
            _current = next;
            SaveToDisk(next);
            snapshot = next.Clone();
        }

        SettingsChanged?.Invoke(this, snapshot);
    }

    private IslandSettings LoadFromDisk()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath);
                var loaded = JsonSerializer.Deserialize<IslandSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    if (!json.Contains("\"SettingsSchemaVersion\"", StringComparison.Ordinal))
                    {
                        loaded.SettingsSchemaVersion = 1;
                        loaded.SuppressNativeVolumeFlyout = true;
                        loaded.ShowSystemNotifications = true;
                        loaded.SuppressDefaultNotificationBanners = true;
                        EnsureDefaults(loaded);
                        SaveToDisk(loaded);
                        return loaded;
                    }

                    EnsureDefaults(loaded);
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to clean defaults if settings file is unreadable or corrupt.
        }

        var defaults = new IslandSettings();
        EnsureDefaults(defaults);
        return defaults;
    }

    private void SaveToDisk(IslandSettings settings)
    {
        var dir = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(settings, JsonOptions);
        var tempPath = $"{_settingsPath}.tmp";
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, _settingsPath, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 3)
                {
                    File.WriteAllText(_settingsPath, json);
                    return;
                }
                Thread.Sleep(8);
            }
        }
    }

    private static void EnsureDefaults(IslandSettings settings)
    {
        settings.Hotkeys ??= HotkeyDefaults.CreateDefaultMap();
        foreach (var (action, defaultShortcut) in HotkeyDefaults.CreateDefaultMap())
        {
            if (!settings.Hotkeys.TryGetValue(action, out var existing) || string.IsNullOrWhiteSpace(existing))
            {
                settings.Hotkeys[action] = defaultShortcut;
            }
        }

        settings.IslandTopOffsetDip =
            double.IsNaN(settings.IslandTopOffsetDip) ||
            double.IsInfinity(settings.IslandTopOffsetDip)
                ? IslandSettings.DefaultIslandTopOffsetDip
                : Math.Clamp(Math.Round(settings.IslandTopOffsetDip, 1), 0.0, 60.0);
        settings.GlassOpacityPercent = Math.Clamp(settings.GlassOpacityPercent, 0.0, 100.0);
        settings.GlassBlurPercent = Math.Clamp(settings.GlassBlurPercent, 0.0, 100.0);
        settings.FontFamily = string.IsNullOrWhiteSpace(settings.FontFamily)
            ? IslandSettings.DefaultFontFamily
            : settings.FontFamily.Trim();
        settings.FontSize = double.IsNaN(settings.FontSize) || double.IsInfinity(settings.FontSize) || settings.FontSize <= 0
            ? IslandSettings.DefaultFontSize
            : Math.Clamp(settings.FontSize, 10.0, 24.0);
        settings.HoverOpenDelayMs = Math.Clamp(settings.HoverOpenDelayMs, 0, 1000);
        settings.HoverCloseDelayMs = Math.Clamp(settings.HoverCloseDelayMs, 100, 2000);
        settings.AnimationSpeedMultiplier =
            double.IsNaN(settings.AnimationSpeedMultiplier) ||
            double.IsInfinity(settings.AnimationSpeedMultiplier) ||
            settings.AnimationSpeedMultiplier <= 0
                ? IslandSettings.DefaultAnimationSpeedMultiplier
                : Math.Clamp(Math.Round(settings.AnimationSpeedMultiplier, 2), 0.4, 2.5);
        settings.TopEdgeRevealSeconds = Math.Clamp(settings.TopEdgeRevealSeconds, 2, 120);
        settings.ScalePercent = Math.Clamp(settings.ScalePercent, 80.0, 140.0);
        settings.MaxClipboardItems = Math.Clamp(settings.MaxClipboardItems, 10, 500);
        settings.LocalServerPort = Math.Clamp(settings.LocalServerPort, 1024, 65535);
        settings.VideoWallpaperPath = (settings.VideoWallpaperPath ?? string.Empty).Trim();
        settings.WallpaperHueDegrees =
            double.IsNaN(settings.WallpaperHueDegrees) || double.IsInfinity(settings.WallpaperHueDegrees)
                ? 0.0
                : Math.Clamp(Math.Round(settings.WallpaperHueDegrees, 1), -180.0, 180.0);
        settings.WallpaperSaturationPercent = ClampPercentOrDefault(settings.WallpaperSaturationPercent, 100.0);
        settings.WallpaperBrightnessPercent = ClampPercentOrDefault(settings.WallpaperBrightnessPercent, 100.0);
        settings.WallpaperContrastPercent = ClampPercentOrDefault(settings.WallpaperContrastPercent, 100.0);
        settings.WallpaperRedPercent = ClampPercentOrDefault(settings.WallpaperRedPercent, 100.0);
        settings.WallpaperGreenPercent = ClampPercentOrDefault(settings.WallpaperGreenPercent, 100.0);
        settings.WallpaperBluePercent = ClampPercentOrDefault(settings.WallpaperBluePercent, 100.0);
    }

    private static double ClampPercentOrDefault(double value, double fallback) =>
        double.IsNaN(value) || double.IsInfinity(value)
            ? fallback
            : Math.Clamp(Math.Round(value, 1), 0.0, 200.0);

    internal static void TryMigrateLegacyFile(string legacyPath, string targetPath)
    {
        try
        {
            if (File.Exists(targetPath) || !File.Exists(legacyPath))
            {
                return;
            }

            var targetDir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(targetDir))
            {
                Directory.CreateDirectory(targetDir);
            }

            File.Copy(legacyPath, targetPath);
        }
        catch
        {
        }
    }

    private static string GetDefaultPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var target = Path.Combine(localAppData, "DynamicNotifier", "settings.json");
        var legacy = Path.Combine(localAppData, "NotchIsland", "settings.json");
        TryMigrateLegacyFile(legacy, target);
        return target;
    }
}
