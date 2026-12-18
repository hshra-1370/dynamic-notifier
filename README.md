# DynamicNotifier

**Version `1.2.0`** · Maintained by **Ruyin Technical Team** · **Open Source (MIT License)**

**DynamicNotifier** is a lightweight, hardware-accelerated Windows 10 / 11 desktop hub built with **WinUI 3**, **Windows Composition (`HostBackdropBrush` + Win2D shaders)**, and **React 19 + [`0kzh/glisse`](https://github.com/0kzh/glisse)** inside WebView2. It transforms the top bezel of your monitor into an interactive **Liquid Glass Dynamic Island** or **Curved Hardware Notch (`S-curve`)** for media controls, synced lyrics, encrypted clipboard history, notifications, quick system toggles, live HDR video wallpapers, and AI coding agent telemetry.

> DynamicNotifier is **100% open source** under the [MIT License](LICENSE). Contributions, issues, and pull requests are welcome.

---

## Key Features & Engineering Highlights

### 1. Liquid Glass Optics & Dual Top-Edge Shapes
- **Curved S-Curve Notch (`Notch`) & Floating Pill (`Island`)**:
  - **Notch mode** renders continuous cubic-Bezier concave top ears (`NotchShapeGeometry`) tangent to `y = 0` at the top bezel—shared uniformly across `Windows.UI.Composition` backdrop masks (`AlwaysActiveAcrylicBackdrop`), Win2D lens highlights (`LiquidGlassLensRenderer`), `Microsoft.UI.Composition` content clipping, and XAML hit-test geometry—leaving zero flat top seams or square cutout artifacts.
  - **Island mode** floats below the top edge with configurable vertical spacing (`IslandTopOffsetDip`).
- **Real-Time Composition Shaders**:
  - Uses `HostBackdropBrush` combined with Win2D `GaussianBlurEffect`, vibrancy saturation boost, luminance compression, translucent smoked tint, convex glass meniscus catchlight, inner Fresnel bezel glow, and subtle chromatic prism edge rims.
  - Supports **Liquid Glass** (adjustable tint/opacity `0–100%` and blur `0–100%`) and **Pure Black** obsidian surfaces.
- **Smooth Fixed-Envelope Animations**:
  - Keeps the underlying transparent `HWND` at a precomputed top-center envelope so expanding/collapsing, switching tabs, and top-edge hide/reveal slides animate without window resize jitter or flickering, with configurable animation speed (`0.4x – 2.5x`), typography (`FontFamily`, `FontSize`), and scale (`80% – 140%`).
  - Optional **Show Only on Desktop** mode with configurable **Top-Edge Hover Reveal** timer (`2–120s`) triggered strictly over the centered notch zone, plus automatic `HWND_TOPMOST` Z-order preservation over active windows.
  - Centered idle digital clock (`HH:mm:ss`) when nothing active is playing.

### 2. Glisse iOS 26 Settings Window (`React 19` + `glisse` in `WebView2`)
- Modern translucent glass sidebar, floating toolbar, live keyword search across all 7 sections (`Appearance`, `Behavior`, `Notifications`, `Flyouts & Privacy`, `Wallpaper`, `Agents & API`, `Shortcuts`), custom sliders, segmented controls, interactive hotkey capture, and dynamic aurora canvas synced in real time to your C# settings (`SettingsWindow`).

### 3. Media Playback & LRCLIB Synced Lyrics
- Automatically syncs with any **Windows SMTC** media source (**Spotify**, **YouTube / Chrome / Edge**, **Apple Music**, **VLC**, etc.).
- Dynamic color extraction (`AlbumColorExtractor`) tints waveforms, highlights, and glass ambient backdrop from current album art.
- Animated multi-bar waveform scrubber and expandable **LRCLIB** timed lyrics drawer with click-to-seek to any timestamp.

### 4. Encrypted Local Clipboard History (`DPAPI`)
- Captures copied **text, links, images, file paths, and pinned snippets** automatically in the background (with off-UI-thread PNG thumbnail encoding and serialized stream lifecycle handling).
- Encrypted per Windows user account via Windows **DPAPI** (`ProtectedData`) in `%LocalAppData%\DynamicNotifier\clipboard.dat` using versioned, debounced background persistence so rapid copies never stall UI animations.
- Automatically filters sensitive entries from password managers (`ClipboardFilter`), reconciles carousel cards incrementally with bounded thumbnail decoding (`DecodePixelWidth`), and lets you search/filter (`All`, `Text`, `Links`, `Images`, `Files`, `Snippets`).

### 5. Top-Edge System Flyouts, Notifications & Privacy Indicators
- **Notification Hub & OSD Replacement**: Surfaces Windows toast notifications and redirected external desktop popups (such as Sheed Notification) at the top island banner and feed tab with optional suppression of native bottom-right toast popups and the default Windows volume popup (`VolumeKeyHook` + `SystemOverlaySuppressor` + `ExternalOverlayNotificationService`).
- **Privacy Indicators & Calls**: Colored indicators and source badges whenever **Microphone** (emerald), **Camera** (orange), or **Screen Capture** (rose) are active, paired with a global **Mic Mute** toggle, live call duration timer, and in-island **Camera Mirror** preview.

### 6. Responsive Control Center (Quick Controls)
- Vertical **Brightness** & **Master Volume** drag/scroll glass capsules plus a **3x2 Quick Action Grid** (**Wi-Fi**, **Bluetooth**, **Night Light**, **Focus**, **Mute**, and **Battery** on laptops / **Live Wallpaper** on desktop PCs) and a **Power Mode** switcher (`Battery` / `Balanced` / `Performance`).
- **Desktop-Friendly Configurable Layout**: Inside **Settings -> Flyouts & Privacy -> Control Center (Quick Controls)**, you can individually hide the **Brightness Slider** (avoids unused `N/A` on external desktop monitors) and/or **Power Mode Bar**—and the Volume capsule & quick toggle tiles automatically expand horizontally and vertically into the reclaimed space.

### 7. Live Video Wallpaper with Occlusion Pause & Real-Time Color Grading
- Borderless background desktop video host (`WallpaperWindow` + `DesktopWallpaperHost`) that plays local MP4/MKV videos behind desktop icons via a single hardware-accelerated `MediaPlayer` FrameServer loop.
- Automatically pauses decoding and GPU rendering whenever an opaque maximized/fullscreen window covers the monitor work area (`DesktopVisibilityDetector.InspectMonitorVisibility`), resuming immediately when the desktop is uncovered.
- Supports real-time Win2D GPU color grading right inside Settings: **Hue (`-180°..+180°`)**, **Grayscale**, **Saturation**, **Brightness**, **Contrast**, and **Red / Green / Blue** channel levels, plus one-click presets.

### 8. AI Coding Agents Monitor, Capture Tools & Localhost CLI/HTTP API
- Monitors active/idle local AI coding tools automatically (**Claude Code**, **Codex CLI**, **Gemini CLI**, **Aider**, **Goose Agent**, **OpenCode**, **Copilot CLI**, **Antigravity Agent**, **Cursor**, **Windsurf**).
- Built-in **Screenshot**, **Region Snip** (`SnipOverlayWindow`), **Screen Recorder (H.264 MP4)**, and instant cursor **Hex Color Picker**.
- Built-in non-privileged loopback HTTP server (`http://127.0.0.1:17420`) and CLI bridge (`notch.cmd`):
  - `GET /health`
  - `GET /api/status`
  - `POST /api/status` or `POST /api/agent` (`{ id, title, detail, source, state, progress, ttlSeconds, isAgent }`)
  - `DELETE /api/status` or `DELETE /api/status/{id}`
  - CLI examples:
    ```bat
    notch health
    notch status --title "Deploy" --detail "Building release" --state running --progress 45
    notch wrap --title "Test Suite" -- dotnet test
    notch clear
    ```

---

## Default Global Hotkeys

All global shortcuts can be customized in **Settings -> Shortcuts**:

| Shortcut | Action |
|---|---|
| `Ctrl+Alt+N` | Open / close (expand/collapse) DynamicNotifier |
| `Ctrl+Alt+P` | Play / pause active SMTC media |
| `Ctrl+Alt+M` | Global microphone mute / unmute across all apps |
| `Ctrl+Alt+H` | Manually slide the island in / out |
| `Ctrl+Alt+S` | Region snip / screenshot to clipboard & `Pictures\DynamicNotifier\Captures` |
| `Ctrl+Alt+C` | Pick Hex color under cursor and copy to clipboard |

---

## Installation Guide

### Option A: End-User Standalone Installer (Recommended)

1. Build or obtain `DynamicNotifier-Setup.exe` (single-file standalone x64 installer—already bundles the **.NET 8 Desktop Runtime** and **Windows App SDK**).
2. **System Requirements**:
   - **OS**: Windows 10 (version 19041 / 2004 or newer) or Windows 11 (`x64`).
   - **Microsoft Edge WebView2 Runtime**: Preinstalled on Windows 11 and most Windows 10 systems. If missing on older Windows 10 machines, install the [Evergreen WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/) once so the Glisse Settings window renders.
3. Run **`DynamicNotifier-Setup.exe`**:
   - Choose install directory (defaults to `%LocalAppData%\Programs\DynamicNotifier`).
   - Select optional Start Menu / Desktop shortcuts and **Start automatically with Windows**.
   - **Automatic Upgrade & Migration**: If you previously installed `NotchIsland`, Setup automatically stops the old process, cleans up legacy shortcuts/registry keys, and preserves your existing settings & encrypted clipboard by migrating them to `%LocalAppData%\DynamicNotifier`.
4. **Silent / Automated Installation Flags**:
   ```powershell
   # Silent install / update into default per-user location and launch automatically:
   .\DynamicNotifier-Setup.exe /S

   # Silent install into a custom folder:
   .\DynamicNotifier-Setup.exe /S /DIR="D:\Apps\DynamicNotifier"

   # Extract standalone payload only without creating shortcuts or registry entries:
   .\DynamicNotifier-Setup.exe /S /EXTRACTONLY /DIR="D:\Portable\DynamicNotifier"
   ```
5. **Uninstalling**:
   - Uninstall cleanly via **Windows Settings -> Apps -> Installed Apps -> DynamicNotifier**, or run `Uninstall.cmd` inside the installation folder.

---

### Option B: Build from Source & Package Installer

#### Prerequisites
1. **Windows 10/11 (x64)** with **WebView2 Runtime**.
2. **[.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)** (`8.0+`) and Windows SDK build tools (`Microsoft.WindowsAppSDK` packages restore automatically via NuGet).
3. **[Node.js 20+](https://nodejs.org/) & npm** (for building the React 19 + Glisse settings bundle).
4. **`.NET Framework 4.x C# Compiler` (`csc.exe`)** included with Windows (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`) if building the standalone `.exe` setup wrapper.

#### Steps
```powershell
# 1. Clone the repository
git clone https://github.com/hshra-1370/dynamic-notifier.git
cd dynamic-notifier

# 2. Build the React + Glisse Settings UI bundle (outputs into src\NotchIsland.App\Assets\SettingsWeb)
cd src\NotchIsland.SettingsWeb
npm install
npm run build
cd ..\..

# 3. Run unit tests (68 tests in NotchIsland.Core.Tests)
dotnet test tests\NotchIsland.Core.Tests\NotchIsland.Core.Tests.csproj -c Release

# 4. Build or run the desktop app directly
dotnet build src\NotchIsland.App\NotchIsland.App.csproj -c Release

# 5. (Optional) Build self-contained standalone DynamicNotifier-Setup.exe and DynamicNotifier-Setup.zip in dist\
powershell -NoProfile -ExecutionPolicy Bypass -File .\installer\build-installer.ps1
```

#### Developer Preview Flags
```powershell
# Render headless visual preview PNGs of all states (idle, music, lyrics, notch, clipboard, controls, settings):
.\src\NotchIsland.App\bin\Release\net8.0-windows10.0.22621.0\win-x64\DynamicNotifier.exe --render-previews .\previews

# Render a PNG snapshot of the installer Setup window:
.\dist\DynamicNotifier-Setup.exe --preview-setup=.\previews\setup-wizard.png
```

---

## Project Structure

```text
dynamic-notifier/
├── Directory.Build.props
├── Launch-NotchIsland.cmd
├── LICENSE                                  # MIT License
├── NotchIsland.sln
├── README.md
├── installer/
│   ├── Setup.manifest                       # PerMonitorV2 DPI setup manifest
│   ├── SetupProgram.cs                      # Standalone x64 installer/uninstaller & Ruyin Setup UI
│   └── build-installer.ps1                  # End-to-end Vite + dotnet publish + Setup compiler
├── src/
│   ├── NotchIsland.Core/                    # Cross-layer models, DPAPI clipboard, LRCLIB, settings & HTTP API
│   ├── NotchIsland.App/                     # WinUI 3 shell, Composition/Win2D glass shaders, Notch geometry & services
│   └── NotchIsland.SettingsWeb/             # React 19 + glisse v1.0.2 Liquid Glass Settings UI (Vite/TypeScript)
└── tests/
    └── NotchIsland.Core.Tests/              # xUnit test suite covering Core logic & persistence
```

---

## Data & Privacy Storage

- **Settings**: `%LocalAppData%\DynamicNotifier\settings.json`
- **Encrypted Clipboard**: `%LocalAppData%\DynamicNotifier\clipboard.dat` (DPAPI `CurrentUser` scope)
- **WebView2 Cache**: `%LocalAppData%\DynamicNotifier\WebView2Data`
- **Captures & Recordings**: `%UserProfile%\Pictures\DynamicNotifier\Captures` & `Recordings`

---

## Changelog

### v1.2.0
- **Centered Notch Top-Edge Reveal**: Restricted top-edge reveal when hidden behind active windows to a centered `3x` notch-width zone (`IsCursorInNotchTopEdgeZone`) with DPI and multi-monitor scaling instead of triggering across the entire top screen edge.
- **Automatic Topmost Z-Order Preservation**: Re-asserts `HWND_TOPMOST` without stealing focus (`SWP_NOACTIVATE`) on show, screen capture/snip restore, display changes, and whenever an external window overlaps the visible pill (`EnsureTopmost` & `FindObscuringWindowAbove`).
- **External Desktop Popup Redirection**: Added `ExternalOverlayNotificationService`, `ExternalNotificationFormatter`, and the `RedirectExternalNotificationPopups` setting/toggle to capture external bottom-right popup alerts (such as Sheed Notification) into the Dynamic Island feed and dismiss the overlay window.
- **Responsive Typography & Borderless Glass Shell**: Added global font family/size scaling (`FontFamily`, `FontSize`) across collapsed/expanded views and borderless interior Liquid Glass sheen without outer strokes.
- **Smart Occlusion-Aware Live Wallpaper**: Upgraded `WallpaperWindow` to a single native-looping hardware decoder (`RealTimePlayback = false`) paired with single-pass `DesktopVisibilityDetector.InspectMonitorVisibility`, halving VRAM usage and automatically pausing wallpaper GPU decoding (`0%`) while opaque maximized/fullscreen windows cover the monitor work area.
- **Clipboard Animation Smoothness & Crash Fixes**: Eliminated progressive animation slowdowns and crashes during clipboard usage via versioned debounced background DPAPI persistence (`ClipboardHistoryStore`), off-UI-thread image thumbnail encoding and stream cleanup (`ClipboardMonitorService`), and incremental clipboard card reconciliation with bounded thumbnail decode sizing (`IslandWindow`).
- **Low-Overhead System Monitors & Backdrop**: Replaced periodic `Process.GetProcesses()` / `Process.GetProcessById` calls with Win32 `Toolhelp32` snapshots (`Win32Native`), deferred `DesktopAcrylicController` resources in `PureBlack` theme (`AlwaysActiveAcrylicBackdrop`), removed global `EVENT_OBJECT_LOCATIONCHANGE` WinEvent hook traffic (`SystemOverlaySuppressor`), throttled fallback WPN database polling when `FileSystemWatcher` is active, and adapted idle/hidden island timers.
- **SMTC & UI Automation Crash Hardening**: Added single-flight async refresh coalescing and null-safe `Controls` access in `SmtcMediaService`, plus `[PreserveSig]` COM signatures and explicit temporary RCW cleanup in `ExternalOverlayNotificationService`.
- **Screen Recording Scanline Fix**: Fixed inverted frames during MP4 screen recording by using bottom-up DIB capture (`biHeight = height`).

### v1.1.0
- **DynamicNotifier Launch & Standalone Setup**: Rebranded from `NotchIsland` to `DynamicNotifier` with standalone x64 setup wizard (`DynamicNotifier-Setup.exe`), automatic legacy settings/clipboard migration, curved S-curve Notch & floating Island geometries, Liquid Glass Composition/Win2D shaders, React 19 + Glisse WebView2 settings UI, SMTC media + LRCLIB synced lyrics, DPAPI clipboard history, Quick Controls, Privacy Indicators, Live HDR Video Wallpaper, and AI Agent Monitor + CLI/HTTP API.

---

## Open Source License & Credits

- Licensed under the **[MIT License](LICENSE)** — free to use, study, modify, and distribute.
- **Technical Team**: **Ruyin**
- Built with [Microsoft Windows App SDK / WinUI 3](https://github.com/microsoft/WindowsAppSDK), [Win2D](https://github.com/microsoft/Win2D), [WinUIEx](https://github.com/dotMorten/WinUIEx), [LRCLIB](https://lrclib.net/), and [`0kzh/glisse`](https://github.com/0kzh/glisse) (`v1.0.2`).
