using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using NotchIsland.App.Views;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace NotchIsland.App.Services;

/// <summary>
/// Renders real WinUI 3 visual states of IslandWindow and SettingsWindow to PNG files for inspection.
/// </summary>
internal static class PreviewRenderer
{
    public static async Task RenderAllAsync(
        IslandWindow islandWindow,
        SettingsService settingsService,
        ClipboardHistoryStore clipboardStore,
        string outputDir,
        string tempSettingsPath,
        string tempClipPath)
    {
        try
        {
            Directory.CreateDirectory(outputDir);
            await Task.Delay(350);

            var artBytes = await CreateSampleAlbumArtPngAsync(160, 160);
            var palette = await BitmapColorExtractor.ExtractPaletteAsync(artBytes);

            // Seed realistic encrypted clipboard entries for preview (reverse-chronological order).
            clipboardStore.AddOrPromote(new ClipboardEntry
            {
                Kind = ClipboardItemKind.Link,
                PreviewText = "https://lrclib.net/docs",
                FullText = "https://lrclib.net/docs",
                SourceApp = "msedge",
                ContentHash = ClipboardFilter.ComputeTextHash(ClipboardItemKind.Link, "https://lrclib.net/docs"),
                IsPinned = true
            });
            var art240 = await CreateSampleAlbumArtPngAsync(240, 240);
            clipboardStore.AddOrPromote(new ClipboardEntry
            {
                Kind = ClipboardItemKind.Image,
                PreviewText = "Image · 240 × 240",
                ImagePngBytes = art240,
                ImageWidth = 240,
                ImageHeight = 240,
                SourceApp = "SnippingTool",
                ContentHash = ClipboardFilter.ComputeHash(art240)
            });
            clipboardStore.AddOrPromote(new ClipboardEntry
            {
                Kind = ClipboardItemKind.Files,
                PreviewText = "Invoice October.pdf",
                FilePaths = new[] { @"C:\DynamicNotifier demo\Invoice October.pdf" },
                SourceApp = "explorer",
                ContentHash = ClipboardFilter.ComputeFilesHash(new[] { @"C:\DynamicNotifier demo\Invoice October.pdf" })
            });
            clipboardStore.AddOrPromote(new ClipboardEntry
            {
                Kind = ClipboardItemKind.Files,
                PreviewText = "3 files · preview-shot.png",
                FilePaths = new[]
                {
                    @"C:\Temp\preview-shot.png",
                    @"C:\Temp\readme.md",
                    @"C:\Temp\notes.txt"
                },
                SourceApp = "explorer",
                ContentHash = ClipboardFilter.ComputeFilesHash(new[]
                {
                    @"C:\Temp\preview-shot.png",
                    @"C:\Temp\readme.md",
                    @"C:\Temp\notes.txt"
                })
            });

            const string sampleLrc = """
                [00:05.00] City lights reflect across the glass
                [00:12.50] Midnight frequencies begin to hum
                [00:21.00] Floating right above the desktop edge
                [00:28.40] Every color shifting with the sound
                [00:36.00] Click a verse to jump right in the beat
                [00:44.20] Quiet shadows fading into gold
                """;

            var lines = LrclibClient.ParseSyncedLrc(sampleLrc);
            var track = new MediaTrackInfo
            {
                Title = "Lightfall (Midnight Mix)",
                Artist = "DynamicNotifier",
                AlbumTitle = "Windows Dynamic Island",
                SourceAppName = "Spotify",
                PlaybackState = MediaPlaybackState.Playing,
                Position = TimeSpan.FromSeconds(30),
                Duration = TimeSpan.FromSeconds(62),
                TimelineUpdatedAt = DateTimeOffset.UtcNow,
                CanPlayPause = true,
                CanNext = true,
                CanPrevious = true,
                CanSeek = true,
                ThumbnailBytes = artBytes,
                Palette = palette
            };
            var lyrics = new LyricsResult(track.CacheKey, lines, HasSyncedLyrics: true, IsInstrumental: false);

            // 0. Idle Collapsed State (00:00:00 clock)
            await islandWindow.SetPreviewStateAsync(
                new MediaTrackInfo(), LyricsResult.Empty(string.Empty), expanded: false, lyricsOpen: false,
                IslandShape.Island, IslandTheme.LiquidGlass);
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "00-idle-clock.png"),
                isNotch: false,
                isGlass: true);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "00-idle-clock-white.png"),
                isNotch: false,
                isGlass: true,
                lightBackground: true);

            // 0b. Idle Collapsed Pill with active privacy source badge (Mic + Cam)
            await islandWindow.SetPreviewStateAsync(
                new MediaTrackInfo(), LyricsResult.Empty(string.Empty), expanded: false, lyricsOpen: false,
                IslandShape.Island, IslandTheme.LiquidGlass,
                privacyOverride: new PrivacyStatusInfo(
                    IsMicInUse: true,
                    IsCameraInUse: true,
                    IsScreenCaptureInUse: false,
                    MicApps: new[] { "Discord" },
                    CameraApps: new[] { "Chrome" },
                    ScreenApps: Array.Empty<string>(),
                    CallDuration: TimeSpan.FromSeconds(42)));
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "00b-idle-privacy.png"),
                isNotch: false,
                isGlass: true);

            // 1. Collapsed Floating Island (Liquid Glass)
            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: false, lyricsOpen: false,
                IslandShape.Island, IslandTheme.LiquidGlass);
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "01-collapsed-island.png"),
                isNotch: false,
                isGlass: true);

            // 2. Expanded Floating Island (Now Playing)
            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: true, lyricsOpen: false,
                IslandShape.Island, IslandTheme.LiquidGlass);
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "02-expanded-music.png"),
                isNotch: false,
                isGlass: true);

            // 2b. Expanded Now Playing with small font (10px) + 95% scale (regression check for Volume visibility)
            settingsService.Update(s =>
            {
                s.FontSize = 10.0;
                s.ScalePercent = 95;
            });
            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: true, lyricsOpen: false,
                IslandShape.Notch, IslandTheme.LiquidGlass);
            await Task.Delay(200);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "02b-media-small-font.png"),
                isNotch: true,
                isGlass: true);

            // 2c. Expanded Now Playing with large Tahoma font (22px) + 95% scale
            settingsService.Update(s =>
            {
                s.FontFamily = "Tahoma";
                s.FontSize = 22.0;
                s.ScalePercent = 95;
            });
            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: true, lyricsOpen: false,
                IslandShape.Island, IslandTheme.LiquidGlass);
            await Task.Delay(200);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "02c-media-large-font.png"),
                isNotch: false,
                isGlass: true);

            // Reset typography before continuing remaining previews
            settingsService.Update(s =>
            {
                s.FontFamily = IslandSettings.DefaultFontFamily;
                s.FontSize = IslandSettings.DefaultFontSize;
                s.ScalePercent = 100;
            });

            // 3. Expanded Floating Island + LRCLIB Synced Lyrics
            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: true, lyricsOpen: true,
                IslandShape.Island, IslandTheme.LiquidGlass);
            await Task.Delay(300);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "03-expanded-lyrics.png"),
                isNotch: false,
                isGlass: true);

            // 4. Top Notch (Pure Black + Curved Liquid Glass Collapsed/Expanded)
            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: true, lyricsOpen: false,
                IslandShape.Notch, IslandTheme.PureBlack);
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "04-notch-pureblack.png"),
                isNotch: true,
                isGlass: false);

            await islandWindow.SetPreviewStateAsync(
                new MediaTrackInfo(), LyricsResult.Empty(string.Empty), expanded: false, lyricsOpen: false,
                IslandShape.Notch, IslandTheme.LiquidGlass);
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "04d-notch-glass-idle.png"),
                isNotch: true,
                isGlass: true);

            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: false, lyricsOpen: false,
                IslandShape.Notch, IslandTheme.LiquidGlass);
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "04b-notch-glass-collapsed.png"),
                isNotch: true,
                isGlass: true);

            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: true, lyricsOpen: false,
                IslandShape.Notch, IslandTheme.LiquidGlass);
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "04c-notch-glass-expanded.png"),
                isNotch: true,
                isGlass: true);

            // 5. Phase 2: Clipboard History Tab (Liquid Glass)
            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: true, lyricsOpen: false,
                IslandShape.Island, IslandTheme.LiquidGlass,
                tab: IslandTab.Clipboard);
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "06-clipboard.png"),
                isNotch: false,
                isGlass: true);

            // 6. Phase 2: Quick Controls Tab (Desktop mode, without AC Power Desktop card)
            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: true, lyricsOpen: false,
                IslandShape.Island, IslandTheme.LiquidGlass,
                tab: IslandTab.Controls,
                batteryOverride: BatteryStatusInfo.Unavailable);
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "07-controls.png"),
                isNotch: false,
                isGlass: true);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "07-controls-white.png"),
                isNotch: false,
                isGlass: true,
                lightBackground: true);

            // 6b. Streamlined Desktop Quick Controls (Brightness + Power Mode bar hidden)
            settingsService.Update(s =>
            {
                s.ShowQuickControlsBrightness = false;
                s.ShowQuickControlsPowerModes = false;
            });
            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: true, lyricsOpen: false,
                IslandShape.Island, IslandTheme.LiquidGlass,
                tab: IslandTab.Controls,
                batteryOverride: BatteryStatusInfo.Unavailable);
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "07b-controls-desktop.png"),
                isNotch: false,
                isGlass: true);

            // 6c. Quick Controls with large font (22px Tahoma) verifying no tile overflow
            settingsService.Update(s =>
            {
                s.ShowQuickControlsBrightness = true;
                s.ShowQuickControlsPowerModes = true;
                s.FontFamily = "Tahoma";
                s.FontSize = 22.0;
                s.ScalePercent = 95;
            });
            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: true, lyricsOpen: false,
                IslandShape.Island, IslandTheme.LiquidGlass,
                tab: IslandTab.Controls,
                batteryOverride: BatteryStatusInfo.Unavailable);
            await Task.Delay(200);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "07c-controls-large-font.png"),
                isNotch: false,
                isGlass: true);
            settingsService.Update(s =>
            {
                s.FontFamily = IslandSettings.DefaultFontFamily;
                s.FontSize = IslandSettings.DefaultFontSize;
                s.ScalePercent = 100;
            });

            // 7. Phase 2: Calls & Privacy Tab (Liquid Glass)
            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: true, lyricsOpen: false,
                IslandShape.Island, IslandTheme.LiquidGlass,
                tab: IslandTab.Calls,
                privacyOverride: new PrivacyStatusInfo(
                    IsMicInUse: true,
                    IsCameraInUse: false,
                    IsScreenCaptureInUse: false,
                    MicApps: new[] { "Discord" },
                    CameraApps: Array.Empty<string>(),
                    ScreenApps: Array.Empty<string>(),
                    CallDuration: TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(42)));
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "08-calls.png"),
                isNotch: false,
                isGlass: true);

            // 8. Incoming Windows Notification Banner + Feed Tab
            var sampleNotifs = new[]
            {
                new SystemNotificationItem(101, "Telegram.TelegramDesktop", "Telegram", "Sara", "Are you free for a quick call?", DateTimeOffset.Now.AddSeconds(-10)),
                new SystemNotificationItem(100, "Microsoft.Office.OUTLOOK.EXE.15", "Outlook", "Sprint Review", "Starts in 10 minutes · Room 3B", DateTimeOffset.Now.AddMinutes(-8))
            };
            await islandWindow.SetPreviewStateAsync(
                new MediaTrackInfo(), LyricsResult.Empty(string.Empty), expanded: false, lyricsOpen: false,
                IslandShape.Island, IslandTheme.LiquidGlass,
                notificationBannerOverride: sampleNotifs[0],
                notificationHistoryOverride: sampleNotifs);
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "09-notification-banner.png"),
                isNotch: false,
                isGlass: true);

            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: true, lyricsOpen: false,
                IslandShape.Island, IslandTheme.LiquidGlass,
                tab: IslandTab.Notifications,
                notificationHistoryOverride: sampleNotifs);
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "10-notifications-tab.png"),
                isNotch: false,
                isGlass: true);

            // 9. Phase 3: Capture, Recorder, Color Picker & AI Agents Tab
            var sampleStatuses = new[]
            {
                new BuildOrAgentStatusItem
                {
                    Id = "agent-proc-claude-code",
                    Title = "Claude Code",
                    Detail = "Refactoring AuthController.cs",
                    Source = "ai-agent",
                    State = AgentRunState.Running,
                    IsAgent = true
                },
                new BuildOrAgentStatusItem
                {
                    Id = "build-vite",
                    Title = "Vite Production Build",
                    Detail = "Bundling chunks",
                    Source = "cli-wrap",
                    State = AgentRunState.Running,
                    ProgressPercent = 72,
                    IsAgent = false
                },
                new BuildOrAgentStatusItem
                {
                    Id = "test-suite",
                    Title = "dotnet test",
                    Detail = "Completed in 1.8s",
                    Source = "localhost",
                    State = AgentRunState.Success,
                    ProgressPercent = 100,
                    IsAgent = false
                }
            };
            await islandWindow.SetPreviewStateAsync(
                track, lyrics, expanded: true, lyricsOpen: false,
                IslandShape.Island, IslandTheme.LiquidGlass,
                tab: IslandTab.Tools,
                statusBoardOverride: sampleStatuses);
            await Task.Delay(250);
            await CaptureOverWallpaperAsync(
                islandWindow.GetPreviewElement(),
                Path.Combine(outputDir, "11-tools-agents.png"),
                isNotch: false,
                isGlass: true);

            // 9. Settings & Global Hotkeys Window (real WebView2 + Glisse Liquid Glass screenshot)
            var settingsWindow = new SettingsWindow(settingsService, hotkeyManager: null, clipboardStore);
            settingsWindow.Activate();
            var settingsPngPath = Path.Combine(outputDir, "05-settings.png");
            var capturedWeb = await settingsWindow.CaptureWebPreviewAsync(settingsPngPath);
            if (!capturedWeb)
            {
                await CaptureDirectAsync(
                    settingsWindow.GetPreviewElement(),
                    settingsPngPath,
                    bgR: 22, bgG: 24, bgB: 32);
            }
            settingsWindow.Close();

            var rebuildCountBeforeSlider = islandWindow.AcrylicEffectRebuildCount;
            settingsService.Update(s =>
            {
                s.Theme = IslandTheme.LiquidGlass;
                s.GlassOpacityPercent = 62;
                s.GlassBlurPercent = 85;
            });
            await Task.Delay(120);
            var rebuildCountAfterSlider = islandWindow.AcrylicEffectRebuildCount;

            settingsService.Update(s => s.Theme = IslandTheme.PureBlack);
            await Task.Delay(80);
            var pureBlackMaskActive = islandWindow.IsAcrylicMaskActive;
            for (var step = 60; step >= 0; step -= 4)
            {
                var captured = step;
                settingsService.Update(s =>
                {
                    s.Theme = captured % 8 == 0 ? IslandTheme.LiquidGlass : IslandTheme.PureBlack;
                    s.GlassOpacityPercent = captured;
                    s.GlassBlurPercent = captured;
                    s.ScalePercent = 95;
                    s.FontSize = 16;
                });
            }
            settingsService.Update(s =>
            {
                s.Shape = IslandShape.Notch;
                s.Theme = IslandTheme.LiquidGlass;
                s.GlassOpacityPercent = 0;
                s.GlassBlurPercent = 0;
                s.FontSize = 16;
                s.ScalePercent = 95;
            });
            await Task.Delay(120);

            using var testAudio = new CoreAudioService();
            testAudio.Initialize();
            var livePrivacy = new PrivacyMonitorService(testAudio).Refresh();

            var maskStatus =
                $"IsMaskActive={islandWindow.IsAcrylicMaskActive}\n" +
                $"IsLiquidGlassShaderActive={islandWindow.IsLiquidGlassShaderActive}\n" +
                $"MaskSurfaceSize={islandWindow.AcrylicMaskSurfaceSize}\n" +
                $"PureBlackMaskActive={pureBlackMaskActive}\n" +
                $"LiveSliderEffectRebuilt={rebuildCountAfterSlider > rebuildCountBeforeSlider} ({rebuildCountBeforeSlider}->{rebuildCountAfterSlider})\n" +
                $"LiveScreenCaptureInUse={livePrivacy.IsScreenCaptureInUse}\n" +
                $"LiveScreenApps={string.Join(",", livePrivacy.ScreenApps)}\n" +
                $"LastMaskError={islandWindow.AcrylicMaskError ?? "none"}\n" +
                $"LastTintUpdateError={islandWindow.AcrylicTintUpdateError ?? "none"}";
            await File.WriteAllTextAsync(Path.Combine(outputDir, "mask-status.txt"), maskStatus);
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(outputDir, "preview-error.txt"), ex.ToString());
        }
        finally
        {
            try
            {
                if (File.Exists(tempSettingsPath))
                {
                    File.Delete(tempSettingsPath);
                }
                if (File.Exists(tempClipPath))
                {
                    File.Delete(tempClipPath);
                }
            }
            catch
            {
            }

            islandWindow.Close();
            Application.Current.Exit();
        }
    }

    private static async Task CaptureDirectAsync(
        FrameworkElement element,
        string outputPath,
        byte bgR,
        byte bgG,
        byte bgB)
    {
        var rtb = new RenderTargetBitmap();
        await rtb.RenderAsync(element);
        var pixels = (await rtb.GetPixelsAsync()).ToArray();
        var w = rtb.PixelWidth;
        var h = rtb.PixelHeight;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        // Composite BGRA premultiplied pixels onto solid dark background.
        for (var i = 0; i < w * h; i++)
        {
            var idx = i * 4;
            var b = pixels[idx];
            var g = pixels[idx + 1];
            var r = pixels[idx + 2];
            var a = pixels[idx + 3] / 255.0;

            pixels[idx] = (byte)Math.Clamp(b + bgB * (1.0 - a), 0, 255);
            pixels[idx + 1] = (byte)Math.Clamp(g + bgG * (1.0 - a), 0, 255);
            pixels[idx + 2] = (byte)Math.Clamp(r + bgR * (1.0 - a), 0, 255);
            pixels[idx + 3] = 255;
        }

        await SaveBgraPngAsync(pixels, w, h, outputPath);
    }

    private static async Task CaptureOverWallpaperAsync(
        FrameworkElement element,
        string outputPath,
        bool isNotch,
        bool isGlass,
        bool lightBackground = false)
    {
        var rtb = new RenderTargetBitmap();
        await rtb.RenderAsync(element);
        var fg = (await rtb.GetPixelsAsync()).ToArray();
        var fw = rtb.PixelWidth;
        var fh = rtb.PixelHeight;
        if (fw <= 0 || fh <= 0)
        {
            return;
        }

        var padX = 110;
        var topOffset = isNotch ? 0 : 18;
        var padBottom = 42;
        var canvasW = fw + padX * 2;
        var canvasH = fh + topOffset + padBottom;
        var outPixels = new byte[canvasW * canvasH * 4];

        // Generate either a bright white page with dark text stripes or an iridescent desktop wallpaper backdrop.
        for (var y = 0; y < canvasH; y++)
        {
            var ny = y / (double)canvasH;
            for (var x = 0; x < canvasW; x++)
            {
                byte r, g, b;
                if (lightBackground)
                {
                    var isLineRow = y % 26 >= 10 && y % 26 <= 14;
                    var isTextCol = x > 60 && x < canvasW - 60 && ((x + y * 3) % 19 > 4);
                    if (isLineRow && isTextCol)
                    {
                        r = 38; g = 42; b = 52;
                    }
                    else
                    {
                        r = 252; g = 252; b = 254;
                    }
                }
                else
                {
                    var nx = x / (double)canvasW;
                    var wave = Math.Sin(nx * 5.2 + ny * 3.1) * 0.5 + 0.5;
                    var glow = Math.Exp(-((nx - 0.52) * (nx - 0.52) * 5.5 + (ny - 0.4) * (ny - 0.4) * 4.0));

                    r = (byte)Math.Clamp(22 + wave * 64 + glow * 135, 0, 255);
                    g = (byte)Math.Clamp(26 + (1.0 - wave) * 45 + glow * 58, 0, 255);
                    b = (byte)Math.Clamp(48 + wave * 95 + glow * 120, 0, 255);
                }

                var idx = (y * canvasW + x) * 4;
                outPixels[idx] = b;
                outPixels[idx + 1] = g;
                outPixels[idx + 2] = r;
                outPixels[idx + 3] = 255;
            }
        }

        // Simulate luminous Apple Liquid Glass blur inside the island silhouette for offline preview.
        if (isGlass)
        {
            var copy = (byte[])outPixels.Clone();
            const int blurRadius = 9;
            for (var y = 0; y < fh; y++)
            {
                for (var x = 0; x < fw; x++)
                {
                    var fgIdx = (y * fw + x) * 4;
                    var fgAlpha = fg[fgIdx + 3];
                    if (fgAlpha == 0)
                    {
                        continue;
                    }
                    var maskWeight = Math.Clamp(fgAlpha / 4.0, 0.0, 1.0);

                    var ox = padX + x;
                    var oy = topOffset + y;
                    long sumB = 0, sumG = 0, sumR = 0;
                    var count = 0;
                    for (var dy = -blurRadius; dy <= blurRadius; dy += 3)
                    {
                        var sy = Math.Clamp(oy + dy, 0, canvasH - 1);
                        for (var dx = -blurRadius; dx <= blurRadius; dx += 3)
                        {
                            var sx = Math.Clamp(ox + dx, 0, canvasW - 1);
                            var sIdx = (sy * canvasW + sx) * 4;
                            sumB += copy[sIdx];
                            sumG += copy[sIdx + 1];
                            sumR += copy[sIdx + 2];
                            count++;
                        }
                    }

                    var avgB = sumB / (double)count;
                    var avgG = sumG / (double)count;
                    var avgR = sumR / (double)count;

                    // Mirror live iOS 26 Dark Liquid Glass pipeline: vibrancy saturation + highlight compression + smoked obsidian tint
                    var lum = 0.2126 * avgR + 0.7152 * avgG + 0.0722 * avgB;
                    const double sat = 1.72;
                    const double gain = 0.50;
                    var vibB = Math.Clamp((lum + (avgB - lum) * sat) * gain + 3.5, 0, 255);
                    var vibG = Math.Clamp((lum + (avgG - lum) * sat) * gain + 2.5, 0, 255);
                    var vibR = Math.Clamp((lum + (avgR - lum) * sat) * gain + 2.0, 0, 255);
                    const double tintAlpha = 0.44;

                    var glassB = Math.Clamp(vibB * (1.0 - tintAlpha) + 28.0 * tintAlpha, 0, 255);
                    var glassG = Math.Clamp(vibG * (1.0 - tintAlpha) + 18.0 * tintAlpha, 0, 255);
                    var glassR = Math.Clamp(vibR * (1.0 - tintAlpha) + 14.0 * tintAlpha, 0, 255);

                    var outIdx = (oy * canvasW + ox) * 4;
                    outPixels[outIdx] = (byte)Math.Clamp(copy[outIdx] * (1.0 - maskWeight) + glassB * maskWeight, 0, 255);
                    outPixels[outIdx + 1] = (byte)Math.Clamp(copy[outIdx + 1] * (1.0 - maskWeight) + glassG * maskWeight, 0, 255);
                    outPixels[outIdx + 2] = (byte)Math.Clamp(copy[outIdx + 2] * (1.0 - maskWeight) + glassR * maskWeight, 0, 255);
                }
            }
        }

        // Alpha-blend rendered XAML tree over wallpaper canvas.
        for (var y = 0; y < fh; y++)
        {
            for (var x = 0; x < fw; x++)
            {
                var fgIdx = (y * fw + x) * 4;
                var a = fg[fgIdx + 3] / 255.0;
                if (a <= 0.001)
                {
                    continue;
                }

                var outIdx = ((topOffset + y) * canvasW + (padX + x)) * 4;
                outPixels[outIdx] = (byte)Math.Clamp(fg[fgIdx] + outPixels[outIdx] * (1.0 - a), 0, 255);
                outPixels[outIdx + 1] = (byte)Math.Clamp(fg[fgIdx + 1] + outPixels[outIdx + 1] * (1.0 - a), 0, 255);
                outPixels[outIdx + 2] = (byte)Math.Clamp(fg[fgIdx + 2] + outPixels[outIdx + 2] * (1.0 - a), 0, 255);
                outPixels[outIdx + 3] = 255;
            }
        }

        await SaveBgraPngAsync(outPixels, canvasW, canvasH, outputPath);
    }

    private static async Task<byte[]> CreateSampleAlbumArtPngAsync(int w, int h)
    {
        var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            var ny = y / (double)h;
            for (var x = 0; x < w; x++)
            {
                var nx = x / (double)w;
                var dx = nx - 0.5;
                var dy = ny - 0.44;
                var dist = Math.Sqrt(dx * dx + dy * dy);

                // Sunset circle on purple-pink twilight gradient (inspired by Lightfall cover).
                var r = (byte)Math.Clamp(115 + (1.0 - ny) * 135, 0, 255);
                var g = (byte)Math.Clamp(34 + (1.0 - ny) * 85, 0, 255);
                var b = (byte)Math.Clamp(155 - nx * 40 + ny * 35, 0, 255);

                if (dist < 0.27 && (ny < 0.52 || ((int)(y / 5)) % 2 == 0))
                {
                    r = 251;
                    g = (byte)Math.Clamp(215 - ny * 120, 90, 240);
                    b = 72;
                }

                var idx = (y * w + x) * 4;
                pixels[idx] = b;
                pixels[idx + 1] = g;
                pixels[idx + 2] = r;
                pixels[idx + 3] = 255;
            }
        }

        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            (uint)w,
            (uint)h,
            96,
            96,
            pixels);
        await encoder.FlushAsync();

        var bytes = new byte[stream.Size];
        stream.Seek(0);
        await stream.ReadAsync(bytes.AsBuffer(), (uint)stream.Size, InputStreamOptions.None);
        return bytes;
    }

    private static async Task SaveBgraPngAsync(byte[] bgraPixels, int width, int height, string outputPath)
    {
        using var fs = File.Create(outputPath);
        using var stream = fs.AsRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            (uint)width,
            (uint)height,
            96,
            96,
            bgraPixels);
        await encoder.FlushAsync();
    }
}
