import { KeyboardEvent, useEffect, useMemo, useState } from "react";
import {
  Button,
  Glass,
  Input,
  ScrollArea,
  SearchField,
  SegmentedControl,
  Select,
  Sidebar,
  SidebarContent,
  SidebarFooter,
  SidebarGroup,
  SidebarGroupContent,
  SidebarGroupLabel,
  SidebarHeader,
  SidebarInset,
  SidebarMenu,
  SidebarMenuButton,
  SidebarMenuItem,
  SidebarProvider,
  Slider,
  Stepper,
  Switch,
  Toolbar,
  ToolbarTitle
} from "glisse";
import {
  HostBridgePayload,
  HotkeyAction,
  IslandSettingsDto,
  SettingsSection
} from "./types";

const DEFAULT_SETTINGS: IslandSettingsDto = {
  Shape: "Island",
  IslandTopOffsetDip: 10,
  Theme: "LiquidGlass",
  GlassOpacityPercent: 18,
  GlassBlurPercent: 40,
  FontFamily: "Segoe UI Variable",
  FontSize: 13.5,
  ExpandOnHover: true,
  HoverOpenDelayMs: 160,
  HoverCloseDelayMs: 320,
  AnimationSpeedMultiplier: 1.0,
  ShowLyricsByDefault: false,
  HideWhenFullscreen: false,
  ShowOnlyOnDesktop: true,
  TopEdgeRevealSeconds: 10,
  ScalePercent: 100,
  SaveClipboardHistory: true,
  MaxClipboardItems: 80,
  ShowSystemFlyouts: true,
  ShowPrivacyDots: true,
  ShowQuickControlsBrightness: true,
  ShowQuickControlsPowerModes: true,
  SuppressNativeVolumeFlyout: true,
  ShowSystemNotifications: true,
  SuppressDefaultNotificationBanners: true,
  RedirectExternalNotificationPopups: true,
  EnableLocalServer: true,
  LocalServerPort: 17420,
  MonitorAiAgents: true,
  EnableVideoWallpaper: false,
  VideoWallpaperPath: "",
  MuteVideoWallpaper: true,
  WallpaperGrayscale: false,
  WallpaperHueDegrees: 0,
  WallpaperSaturationPercent: 100,
  WallpaperBrightnessPercent: 100,
  WallpaperContrastPercent: 100,
  WallpaperRedPercent: 100,
  WallpaperGreenPercent: 100,
  WallpaperBluePercent: 100,
  Hotkeys: {
    ToggleIsland: "Ctrl+Alt+N",
    PlayPauseMedia: "Ctrl+Alt+P",
    ToggleMicMute: "Ctrl+Alt+M",
    ToggleIslandVisibility: "Ctrl+Alt+H",
    CaptureScreenshot: "Ctrl+Alt+S",
    PickHexColor: "Ctrl+Alt+C"
  }
};

const SECTION_META: {
  id: SettingsSection;
  label: string;
  subtitle: string;
  keywords: string;
}[] = [
  {
    id: "appearance",
    label: "Appearance",
    subtitle: "Shape, liquid glass optics, typography & scale",
    keywords: "shape island notch distance top edge surface liquid glass black opacity blur font size scale"
  },
  {
    id: "behavior",
    label: "Behavior",
    subtitle: "Hover triggers, spring animation speed & desktop visibility",
    keywords: "hover delay animation speed slow fast snappy desktop peek lyrics startup windows"
  },
  {
    id: "notifications",
    label: "Notifications",
    subtitle: "Dynamic Island notifications & Windows bottom-right banners",
    keywords: "notification notifications windows bottom popup toast banner hide suppress close disable quiet focus sheed antivirus shield"
  },
  {
    id: "privacy",
    label: "Flyouts & Privacy",
    subtitle: "Quick controls layout, OSD flyouts, clipboard & privacy",
    keywords: "clipboard dpapi flyouts volume brightness battery power mode quick controls desktop laptop osd privacy dots mic cam"
  },
  {
    id: "wallpaper",
    label: "Wallpaper",
    subtitle: "Live HDR video wallpaper & Hue / Color / Tone grading",
    keywords: "video wallpaper mp4 mkv hdr hue saturation brightness contrast grayscale red green blue filter"
  },
  {
    id: "agents",
    label: "Agents & API",
    subtitle: "AI coding agent monitor & localhost status HTTP/CLI server",
    keywords: "ai agents claude codex gemini cursor localhost server port api cli"
  },
  {
    id: "shortcuts",
    label: "Shortcuts",
    subtitle: "Global keyboard shortcuts active across all Windows apps",
    keywords: "hotkey shortcut keyboard keybind ctrl alt"
  }
];

const HOTKEY_INFO: { action: HotkeyAction; title: string; desc: string }[] = [
  { action: "ToggleIsland", title: "Open / Close Island", desc: "Expand or collapse the Dynamic Island card." },
  { action: "PlayPauseMedia", title: "Play / Pause Media", desc: "Toggle playback on the active SMTC player." },
  { action: "ToggleMicMute", title: "Global Microphone Mute", desc: "Mute or unmute microphone input across all apps." },
  { action: "ToggleIslandVisibility", title: "Show / Hide Island", desc: "Slide the top notch in or out manually." },
  { action: "CaptureScreenshot", title: "Screenshot / Snip", desc: "Capture screen or region and copy to clipboard." },
  { action: "PickHexColor", title: "Hex Color Picker", desc: "Copy the Hex color under the cursor immediately." }
];

function postToHost(payload: Record<string, unknown>) {
  window.chrome?.webview?.postMessage(payload);
}

function formatKeyEventToShortcut(e: React.KeyboardEvent<HTMLButtonElement>): string | null {
  const mods: string[] = [];
  if (e.ctrlKey) mods.push("Ctrl");
  if (e.altKey) mods.push("Alt");
  if (e.shiftKey) mods.push("Shift");
  if (e.metaKey) mods.push("Win");
  if (mods.length === 0) return null;

  const ignoreKeys = new Set(["Control", "Alt", "Shift", "Meta"]);
  if (ignoreKeys.has(e.key)) return null;

  let keyName = "";
  if (e.code.startsWith("Key") && e.code.length === 4) {
    keyName = e.code.slice(3).toUpperCase();
  } else if (e.code.startsWith("Digit") && e.code.length === 6) {
    keyName = e.code.slice(5);
  } else if (/^F([1-9]|1[0-2])$/.test(e.key)) {
    keyName = e.key.toUpperCase();
  } else {
    const map: Record<string, string> = {
      " ": "Space",
      Spacebar: "Space",
      Enter: "Enter",
      Tab: "Tab",
      Escape: "Esc",
      Backspace: "Backspace",
      Delete: "Delete",
      Insert: "Insert",
      Home: "Home",
      End: "End",
      PageUp: "PageUp",
      PageDown: "PageDown",
      ArrowUp: "Up",
      ArrowDown: "Down",
      ArrowLeft: "Left",
      ArrowRight: "Right",
      PrintScreen: "PrintScreen",
      Pause: "Pause",
      "+": "Plus",
      "=": "Plus",
      "-": "Minus",
      ",": "Comma",
      ".": "Period",
      "/": "Slash",
      "\\": "Backslash",
      "`": "Grave"
    };
    keyName = map[e.key] ?? "";
  }

  if (!keyName) return null;
  return `${mods.join("+")}+${keyName}`;
}

export default function App() {
  const [settings, setSettings] = useState<IslandSettingsDto>(DEFAULT_SETTINGS);
  const [fontFamilies, setFontFamilies] = useState<string[]>([
    "Segoe UI Variable",
    "Segoe UI",
    "Cascadia Mono",
    "Yekan"
  ]);
  const [startWithWindows, setStartWithWindows] = useState(false);
  const [settingsPath, setSettingsPath] = useState("");
  const [clipboardPath, setClipboardPath] = useState("");
  const [hotkeyErrors, setHotkeyErrors] = useState<string[]>([]);
  const [hotkeyCaptureErrors, setHotkeyCaptureErrors] = useState<Record<string, string>>({});
  const [activeSection, setActiveSection] = useState<SettingsSection>("appearance");
  const [searchQuery, setSearchQuery] = useState("");
  const [capturingAction, setCapturingAction] = useState<HotkeyAction | null>(null);

  useEffect(() => {
    const onMessage = (event: { data: HostBridgePayload }) => {
      const payload = event.data;
      if (!payload || payload.type !== "state") return;
      setSettings(payload.settings);
      if (Array.isArray(payload.fontFamilies) && payload.fontFamilies.length > 0) {
        setFontFamilies(payload.fontFamilies);
      }
      setStartWithWindows(Boolean(payload.startWithWindows));
      setSettingsPath(payload.settingsPath || "");
      setClipboardPath(payload.clipboardPath || "");
      setHotkeyErrors(Array.isArray(payload.hotkeyErrors) ? payload.hotkeyErrors : []);
    };

    window.chrome?.webview?.addEventListener("message", onMessage);
    postToHost({ type: "ready" });
    return () => {
      window.chrome?.webview?.removeEventListener("message", onMessage);
    };
  }, []);

  const patchSettings = (partial: Partial<IslandSettingsDto>) => {
    setSettings((prev) => ({ ...prev, ...partial }));
    postToHost({ type: "updateSettings", patch: partial });
  };

  const fontItems = useMemo(() => {
    const set = new Set<string>(fontFamilies);
    if (settings.FontFamily) set.add(settings.FontFamily);
    return Array.from(set).map((f) => ({ value: f, label: f }));
  }, [fontFamilies, settings.FontFamily]);

  const animPresetValue = useMemo(() => {
    const s = settings.AnimationSpeedMultiplier;
    if (Math.abs(s - 0.6) < 0.05) return "0.6";
    if (Math.abs(s - 1.0) < 0.05) return "1.0";
    if (Math.abs(s - 1.5) < 0.05) return "1.5";
    if (Math.abs(s - 2.0) < 0.05) return "2.0";
    return null;
  }, [settings.AnimationSpeedMultiplier]);

  const wallpaperPresetValue = useMemo(() => {
    const neutralTone =
      Math.abs(settings.WallpaperHueDegrees) < 1 &&
      Math.abs(settings.WallpaperBrightnessPercent - 100) < 1 &&
      Math.abs(settings.WallpaperContrastPercent - 100) < 1;

    if (
      !settings.WallpaperGrayscale &&
      neutralTone &&
      Math.abs(settings.WallpaperSaturationPercent - 100) < 1 &&
      Math.abs(settings.WallpaperRedPercent - 100) < 1 &&
      Math.abs(settings.WallpaperGreenPercent - 100) < 1 &&
      Math.abs(settings.WallpaperBluePercent - 100) < 1
    ) {
      return "normal";
    }
    if (
      settings.WallpaperGrayscale &&
      neutralTone &&
      Math.abs(settings.WallpaperRedPercent - 100) < 1 &&
      Math.abs(settings.WallpaperGreenPercent - 100) < 1 &&
      Math.abs(settings.WallpaperBluePercent - 100) < 1
    ) {
      return "gray";
    }
    if (
      !settings.WallpaperGrayscale &&
      neutralTone &&
      Math.abs(settings.WallpaperRedPercent - 135) < 1 &&
      Math.abs(settings.WallpaperGreenPercent - 96) < 1 &&
      Math.abs(settings.WallpaperBluePercent - 65) < 1
    ) {
      return "warm";
    }
    if (
      !settings.WallpaperGrayscale &&
      neutralTone &&
      Math.abs(settings.WallpaperRedPercent - 72) < 1 &&
      Math.abs(settings.WallpaperGreenPercent - 102) < 1 &&
      Math.abs(settings.WallpaperBluePercent - 142) < 1
    ) {
      return "cool";
    }
    if (
      !settings.WallpaperGrayscale &&
      neutralTone &&
      Math.abs(settings.WallpaperRedPercent - 68) < 1 &&
      Math.abs(settings.WallpaperGreenPercent - 138) < 1 &&
      Math.abs(settings.WallpaperBluePercent - 82) < 1
    ) {
      return "green";
    }
    return null;
  }, [settings]);

  const applyWallpaperPreset = (preset: string) => {
    const base = {
      WallpaperHueDegrees: 0,
      WallpaperBrightnessPercent: 100,
      WallpaperContrastPercent: 100
    };
    if (preset === "gray") {
      patchSettings({
        ...base,
        WallpaperGrayscale: true,
        WallpaperRedPercent: 100,
        WallpaperGreenPercent: 100,
        WallpaperBluePercent: 100
      });
    } else if (preset === "warm") {
      patchSettings({
        ...base,
        WallpaperGrayscale: false,
        WallpaperSaturationPercent: 112,
        WallpaperRedPercent: 135,
        WallpaperGreenPercent: 96,
        WallpaperBluePercent: 65
      });
    } else if (preset === "cool") {
      patchSettings({
        ...base,
        WallpaperGrayscale: false,
        WallpaperSaturationPercent: 108,
        WallpaperRedPercent: 72,
        WallpaperGreenPercent: 102,
        WallpaperBluePercent: 142
      });
    } else if (preset === "green") {
      patchSettings({
        ...base,
        WallpaperGrayscale: false,
        WallpaperSaturationPercent: 110,
        WallpaperRedPercent: 68,
        WallpaperGreenPercent: 138,
        WallpaperBluePercent: 82
      });
    } else {
      patchSettings({
        ...base,
        WallpaperGrayscale: false,
        WallpaperSaturationPercent: 100,
        WallpaperRedPercent: 100,
        WallpaperGreenPercent: 100,
        WallpaperBluePercent: 100
      });
    }
  };

  const trimmedSearch = searchQuery.trim().toLowerCase();
  const visibleSections = useMemo(() => {
    if (!trimmedSearch) {
      return [activeSection];
    }
    return SECTION_META.filter(
      (s) =>
        s.label.toLowerCase().includes(trimmedSearch) ||
        s.subtitle.toLowerCase().includes(trimmedSearch) ||
        s.keywords.includes(trimmedSearch)
    ).map((s) => s.id);
  }, [trimmedSearch, activeSection]);

  const activeMeta =
    SECTION_META.find((s) => s.id === activeSection) ?? SECTION_META[0];

  const handleShortcutKeyDown = (
    action: HotkeyAction,
    e: KeyboardEvent<HTMLButtonElement>
  ) => {
    e.preventDefault();
    e.stopPropagation();
    const formatted = formatKeyEventToShortcut(e);
    if (!formatted) {
      setHotkeyCaptureErrors((prev) => ({
        ...prev,
        [action]: "Include Ctrl, Alt, Shift, or Win + a key."
      }));
      return;
    }

    setHotkeyCaptureErrors((prev) => {
      const next = { ...prev };
      delete next[action];
      return next;
    });
    setCapturingAction(null);
    setSettings((prev) => ({
      ...prev,
      Hotkeys: { ...prev.Hotkeys, [action]: formatted }
    }));
    postToHost({ type: "updateHotkey", action, shortcut: formatted });
  };

  const videoFileName = useMemo(() => {
    if (!settings.VideoWallpaperPath) return "No local video selected (.mp4, .mkv, .mov, .webm)";
    const parts = settings.VideoWallpaperPath.split(/[\\/]/);
    return parts[parts.length - 1] || settings.VideoWallpaperPath;
  }, [settings.VideoWallpaperPath]);

  return (
    <div className="app-shell">
      <div className="backdrop-canvas" data-glisse-backdrop aria-hidden="true" />

      <SidebarProvider defaultOpen={true} breakpoint={560} className="sidebar-root">
        <Sidebar
          collapsible="none"
          value={activeSection}
          onValueChange={(val) => {
            setSearchQuery("");
            setActiveSection(val as SettingsSection);
          }}
        >
          <SidebarHeader>
            <div className="sidebar-brand">
              <div className="sidebar-logo">
                <svg width="16" height="16" viewBox="0 0 24 24" fill="none">
                  <rect x="3" y="8" width="18" height="8" rx="4" stroke="white" strokeWidth="2" />
                  <circle cx="8" cy="12" r="1.5" fill="#60A5FA" />
                </svg>
              </div>
              <div>
                <div className="sidebar-brand-title">DynamicNotifier</div>
                <div className="sidebar-brand-sub">v1.2.0 · Team Ruyin</div>
              </div>
            </div>
          </SidebarHeader>

          <SidebarContent>
            <SidebarGroup>
              <SidebarGroupLabel>Preferences</SidebarGroupLabel>
              <SidebarGroupContent>
                <SidebarMenu>
                  {SECTION_META.map((sec) => (
                    <SidebarMenuItem key={sec.id}>
                      <SidebarMenuButton
                        value={sec.id}
                        isActive={!trimmedSearch && activeSection === sec.id}
                        onClick={() => {
                          setSearchQuery("");
                          setActiveSection(sec.id);
                        }}
                      >
                        <span>{sec.label}</span>
                      </SidebarMenuButton>
                    </SidebarMenuItem>
                  ))}
                </SidebarMenu>
              </SidebarGroupContent>
            </SidebarGroup>
          </SidebarContent>

          <SidebarFooter>
            {settingsPath && (
              <div className="sidebar-foot-meta" title={`${settingsPath}\n${clipboardPath}`}>
                Stored locally in AppData
              </div>
            )}
          </SidebarFooter>
        </Sidebar>

        <SidebarInset className="content-inset">
          <div className="floating-toolbar-wrap">
            <Toolbar
              items={[
                <ToolbarTitle
                  key="title"
                  title={trimmedSearch ? `Search: "${searchQuery}"` : activeMeta.label}
                  subtitle={
                    trimmedSearch
                      ? `${visibleSections.length} matching categories`
                      : activeMeta.subtitle
                  }
                />,
                "spacer",
                <SearchField
                  key="search"
                  size="sm"
                  placeholder="Search settings"
                  value={searchQuery}
                  onValueChange={setSearchQuery}
                  style={{ width: 196 }}
                />
              ]}
            />
          </div>

          <ScrollArea bar={64} className="main-scroll">
            <div className="main-stack">
              {visibleSections.length === 0 && (
                <Glass variant="regular" className="glass-section-card">
                  <div className="setting-title">No matching settings</div>
                  <div className="setting-desc">
                    Try another keyword like Shape, Hue, Font, Speed, Wallpaper, or Hotkey.
                  </div>
                </Glass>
              )}

              {visibleSections.includes("appearance") && (
                <>
                  <div className="section-header-label">Appearance &amp; Liquid Glass</div>
                  <Glass variant="regular" className="glass-section-card">
                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Shape</div>
                        <div className="setting-desc">
                          Floating pill below the top edge, or a notch attached flush to it.
                        </div>
                      </div>
                      <SegmentedControl
                        size="md"
                        value={settings.Shape}
                        onValueChange={(v) =>
                          patchSettings({ Shape: v === "Notch" ? "Notch" : "Island" })
                        }
                        items={[
                          { value: "Island", label: "Island" },
                          { value: "Notch", label: "Notch" }
                        ]}
                      />
                    </div>

                    <div className="slider-block">
                      <div className="slider-head">
                        <span>
                          Top Edge Distance
                          {settings.Shape !== "Island" ? " (Island shape only)" : ""}
                        </span>
                        <span className="setting-value-badge">
                          {Math.round(settings.IslandTopOffsetDip)} px
                        </span>
                      </div>
                      <Slider
                        min={0}
                        max={60}
                        step={1}
                        disabled={settings.Shape !== "Island"}
                        value={settings.IslandTopOffsetDip}
                        onValueChange={(v) => patchSettings({ IslandTopOffsetDip: v })}
                      />
                    </div>

                    <div className="hairline-sep" />

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Surface Material</div>
                        <div className="setting-desc">
                          iOS 26 translucent Liquid Glass over desktop, or crisp Pure Black obsidian.
                        </div>
                      </div>
                      <SegmentedControl
                        size="md"
                        value={settings.Theme}
                        onValueChange={(v) =>
                          patchSettings({
                            Theme: v === "PureBlack" ? "PureBlack" : "LiquidGlass"
                          })
                        }
                        items={[
                          { value: "LiquidGlass", label: "Liquid Glass" },
                          { value: "PureBlack", label: "Pure Black" }
                        ]}
                      />
                    </div>

                    <div className="grid-2">
                      <div className="slider-block">
                        <div className="slider-head">
                          <span>Glass Tint / Opacity</span>
                          <span className="setting-value-badge">
                            {Math.round(settings.GlassOpacityPercent)}%
                          </span>
                        </div>
                        <Slider
                          min={0}
                          max={100}
                          step={2}
                          value={settings.GlassOpacityPercent}
                          onValueChange={(v) => patchSettings({ GlassOpacityPercent: v })}
                        />
                      </div>

                      <div className="slider-block">
                        <div className="slider-head">
                          <span>Glass Frost / Blur</span>
                          <span className="setting-value-badge">
                            {Math.round(settings.GlassBlurPercent)}%
                          </span>
                        </div>
                        <Slider
                          min={0}
                          max={100}
                          step={5}
                          value={settings.GlassBlurPercent}
                          onValueChange={(v) => patchSettings({ GlassBlurPercent: v })}
                        />
                      </div>
                    </div>

                    <div className="hairline-sep" />

                    <div className="grid-2">
                      <div className="slider-block">
                        <div className="slider-head">
                          <span>Font Family</span>
                        </div>
                        <Select
                          size="md"
                          items={fontItems}
                          value={settings.FontFamily}
                          onValueChange={(v) => patchSettings({ FontFamily: v })}
                          style={{ width: "100%" }}
                        />
                      </div>

                      <div className="slider-block">
                        <div className="slider-head">
                          <span>Font Size</span>
                          <span className="setting-value-badge">
                            {Number(settings.FontSize.toFixed(1))} px
                          </span>
                        </div>
                        <Slider
                          min={10}
                          max={24}
                          step={0.5}
                          value={settings.FontSize}
                          onValueChange={(v) => patchSettings({ FontSize: v })}
                        />
                      </div>
                    </div>

                    <div className="font-preview-card">
                      <div
                        className="font-preview-sample"
                        style={{
                          fontFamily: settings.FontFamily,
                          fontSize: `${Math.min(24, Math.max(10, settings.FontSize))}px`
                        }}
                      >
                        00:00:00 &nbsp;•&nbsp; Now Playing / متن آزمایشی
                      </div>
                      <Button
                        size="sm"
                        variant="glass"
                        onClick={() =>
                          patchSettings({
                            FontFamily: "Segoe UI Variable",
                            FontSize: 13.5
                          })
                        }
                      >
                        Reset
                      </Button>
                    </div>

                    <div className="slider-block">
                      <div className="slider-head">
                        <span>Island Scale</span>
                        <span className="setting-value-badge">
                          {Math.round(settings.ScalePercent)}%
                        </span>
                      </div>
                      <Slider
                        min={85}
                        max={130}
                        step={5}
                        value={settings.ScalePercent}
                        onValueChange={(v) => patchSettings({ ScalePercent: v })}
                      />
                    </div>
                  </Glass>
                </>
              )}

              {visibleSections.includes("behavior") && (
                <>
                  <div className="section-header-label">Behavior &amp; Motion</div>
                  <Glass variant="regular" className="glass-section-card">
                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Expand on Hover</div>
                        <div className="setting-desc">
                          Automatically expand the Dynamic Island when moving the cursor over the pill.
                        </div>
                      </div>
                      <Switch
                        checked={settings.ExpandOnHover}
                        onCheckedChange={(on) => patchSettings({ ExpandOnHover: on })}
                      />
                    </div>

                    <div className="slider-block">
                      <div className="slider-head">
                        <span>Hover Open Delay</span>
                        <span className="setting-value-badge">
                          {Math.round(settings.HoverOpenDelayMs)} ms
                        </span>
                      </div>
                      <Slider
                        min={0}
                        max={500}
                        step={20}
                        value={settings.HoverOpenDelayMs}
                        onValueChange={(v) => patchSettings({ HoverOpenDelayMs: v })}
                      />
                    </div>

                    <div className="hairline-sep" />

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Animation Speed</div>
                        <div className="setting-desc">
                          Control expand, collapse, and top-edge slide transition velocity.
                        </div>
                      </div>
                      <span className="setting-value-badge">
                        {settings.AnimationSpeedMultiplier.toFixed(1)}x (
                        {Math.round(settings.AnimationSpeedMultiplier * 100)}%)
                      </span>
                    </div>

                    <div className="segmented-full">
                      <SegmentedControl
                        size="md"
                        value={animPresetValue}
                        onValueChange={(val) => {
                          const parsed = parseFloat(val);
                          if (!Number.isNaN(parsed)) {
                            patchSettings({ AnimationSpeedMultiplier: parsed });
                          }
                        }}
                        items={[
                          { value: "0.6", label: "Slow" },
                          { value: "1.0", label: "Normal" },
                          { value: "1.5", label: "Fast" },
                          { value: "2.0", label: "Snappy" }
                        ]}
                      />
                    </div>

                    <Slider
                      min={0.4}
                      max={2.5}
                      step={0.1}
                      value={settings.AnimationSpeedMultiplier}
                      onValueChange={(v) =>
                        patchSettings({
                          AnimationSpeedMultiplier: Math.round(v * 10) / 10
                        })
                      }
                    />

                    <div className="hairline-sep" />

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Show Only on Desktop</div>
                        <div className="setting-desc">
                          Slide cleanly out over active apps until hovering the top-center notch area.
                        </div>
                      </div>
                      <Switch
                        checked={settings.ShowOnlyOnDesktop}
                        onCheckedChange={(on) => patchSettings({ ShowOnlyOnDesktop: on })}
                      />
                    </div>

                    <div className="slider-block">
                      <div className="slider-head">
                        <span>Top-Edge Peek Duration</span>
                        <span className="setting-value-badge">
                          {Math.round(settings.TopEdgeRevealSeconds)} s
                        </span>
                      </div>
                      <Slider
                        min={2}
                        max={60}
                        step={1}
                        disabled={!settings.ShowOnlyOnDesktop}
                        value={settings.TopEdgeRevealSeconds}
                        onValueChange={(v) => patchSettings({ TopEdgeRevealSeconds: v })}
                      />
                    </div>

                    <div className="hairline-sep" />

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Open Lyrics Drawer by Default</div>
                        <div className="setting-desc">
                          Expand synced LRCLIB lyrics immediately when opening Media.
                        </div>
                      </div>
                      <Switch
                        checked={settings.ShowLyricsByDefault}
                        onCheckedChange={(on) => patchSettings({ ShowLyricsByDefault: on })}
                      />
                    </div>

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Start with Windows</div>
                        <div className="setting-desc">
                          Launch DynamicNotifier automatically when signing in to Windows.
                        </div>
                      </div>
                      <Switch
                        checked={startWithWindows}
                        onCheckedChange={(on) => {
                          setStartWithWindows(on);
                          postToHost({ type: "setStartWithWindows", enabled: on });
                        }}
                      />
                    </div>
                  </Glass>
                </>
              )}

              {visibleSections.includes("notifications") && (
                <>
                  <div className="section-header-label">Windows &amp; Island Notifications</div>
                  <Glass variant="regular" className="glass-section-card">
                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Show Notifications in Dynamic Island</div>
                        <div className="setting-desc">
                          Display incoming Windows toast notifications in the top island banner and feed tab.
                        </div>
                      </div>
                      <Switch
                        checked={settings.ShowSystemNotifications}
                        onCheckedChange={(on) =>
                          patchSettings({ ShowSystemNotifications: on })
                        }
                      />
                    </div>

                    <div className="hairline-sep" />

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Hide Windows Bottom Notification Popups</div>
                        <div className="setting-desc">
                          Suppress native Windows bottom-right toast banners so notifications do not appear at the bottom too.
                        </div>
                      </div>
                      <Switch
                        checked={settings.SuppressDefaultNotificationBanners}
                        onCheckedChange={(on) =>
                          patchSettings({ SuppressDefaultNotificationBanners: on })
                        }
                      />
                    </div>

                    <div className="hairline-sep" />

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Redirect Antivirus &amp; Custom Popups (Sheed)</div>
                        <div className="setting-desc">
                          Move bottom-right custom app popups (such as Sheed Antivirus alerts) into the Dynamic Island and close the bottom window.
                        </div>
                      </div>
                      <Switch
                        checked={settings.RedirectExternalNotificationPopups}
                        onCheckedChange={(on) =>
                          patchSettings({ RedirectExternalNotificationPopups: on })
                        }
                      />
                    </div>

                    <div className="hairline-sep" />

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Windows Notification Settings</div>
                        <div className="setting-desc">
                          Open Windows System Notification &amp; Do Not Disturb settings for per-app control.
                        </div>
                      </div>
                      <Button
                        size="sm"
                        variant="glass"
                        onClick={() => postToHost({ type: "openWindowsNotificationSettings" })}
                      >
                        Open Windows Settings
                      </Button>
                    </div>
                  </Glass>
                </>
              )}

              {visibleSections.includes("privacy") && (
                <>
                  <div className="section-header-label">Clipboard, Flyouts &amp; Privacy</div>
                  <Glass variant="regular" className="glass-section-card">
                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Encrypted Clipboard History (DPAPI)</div>
                        <div className="setting-desc">
                          Save copied text, links, images, and files encrypted locally (ignores password managers).
                        </div>
                      </div>
                      <Switch
                        checked={settings.SaveClipboardHistory}
                        onCheckedChange={(on) => patchSettings({ SaveClipboardHistory: on })}
                      />
                    </div>

                    <div className="hairline-sep" />

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Top-Edge System Flyouts</div>
                        <div className="setting-desc">
                          Display volume, brightness, battery, and mic alerts in the island pill.
                        </div>
                      </div>
                      <Switch
                        checked={settings.ShowSystemFlyouts}
                        onCheckedChange={(on) => patchSettings({ ShowSystemFlyouts: on })}
                      />
                    </div>

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Suppress Native Volume OSD</div>
                        <div className="setting-desc">
                          Hide the default Windows top-left/bottom volume popup on key presses.
                        </div>
                      </div>
                      <Switch
                        checked={settings.SuppressNativeVolumeFlyout}
                        onCheckedChange={(on) =>
                          patchSettings({ SuppressNativeVolumeFlyout: on })
                        }
                      />
                    </div>

                    <div className="hairline-sep" />

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Privacy Dots on Idle Pill</div>
                        <div className="setting-desc">
                          Show orange, emerald, or rose dots when mic, camera, or recording is active.
                        </div>
                      </div>
                      <Switch
                        checked={settings.ShowPrivacyDots}
                        onCheckedChange={(on) => patchSettings({ ShowPrivacyDots: on })}
                      />
                    </div>
                  </Glass>

                  <div className="section-header-label">Control Center (Quick Controls)</div>
                  <Glass variant="regular" className="glass-section-card">
                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Show Brightness Slider</div>
                        <div className="setting-desc">
                          Show the display brightness pill in Quick Controls. Disable on desktop monitors so Volume and tiles expand into the space.
                        </div>
                      </div>
                      <Switch
                        checked={settings.ShowQuickControlsBrightness}
                        onCheckedChange={(on) =>
                          patchSettings({ ShowQuickControlsBrightness: on })
                        }
                      />
                    </div>

                    <div className="hairline-sep" />

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Show Power Mode Bar (Battery / Balanced / Performance)</div>
                        <div className="setting-desc">
                          Show the bottom power preset bar in Quick Controls. Disable on desktops to enlarge the remaining controls and trim height.
                        </div>
                      </div>
                      <Switch
                        checked={settings.ShowQuickControlsPowerModes}
                        onCheckedChange={(on) =>
                          patchSettings({ ShowQuickControlsPowerModes: on })
                        }
                      />
                    </div>
                  </Glass>
                </>
              )}

              {visibleSections.includes("wallpaper") && (
                <>
                  <div className="section-header-label">Live Video Wallpaper &amp; Hue</div>
                  <Glass variant="regular" className="glass-section-card">
                    <div className="file-picker-row">
                      <div className="file-path-pill" title={settings.VideoWallpaperPath}>
                        {videoFileName}
                      </div>
                      <Button
                        size="sm"
                        variant="filled"
                        onClick={() => postToHost({ type: "browseVideoWallpaper" })}
                      >
                        Choose Video...
                      </Button>
                      <Button
                        size="sm"
                        variant="glass"
                        disabled={!settings.VideoWallpaperPath}
                        onClick={() => postToHost({ type: "clearVideoWallpaper" })}
                      >
                        Clear
                      </Button>
                    </div>

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Live Desktop Wallpaper (HDR / 10-bit)</div>
                        <div className="setting-desc">
                          Play local video continuously behind desktop icons with seamless loop.
                        </div>
                      </div>
                      <Switch
                        checked={settings.EnableVideoWallpaper}
                        onCheckedChange={(on) => patchSettings({ EnableVideoWallpaper: on })}
                      />
                    </div>

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Mute Wallpaper Audio</div>
                        <div className="setting-desc">Keep background wallpaper playback silent.</div>
                      </div>
                      <Switch
                        checked={settings.MuteVideoWallpaper}
                        disabled={!settings.EnableVideoWallpaper}
                        onCheckedChange={(on) => patchSettings({ MuteVideoWallpaper: on })}
                      />
                    </div>

                    <div className="hairline-sep" />

                    <div className="setting-row-col">
                      <div className="setting-copy">
                        <div className="setting-title">Hue, Color &amp; Tone Filter</div>
                        <div className="setting-desc">
                          Rotate color hue, tune saturation, brightness, contrast, or R/G/B spectrum.
                        </div>
                      </div>

                      <div className="segmented-full">
                        <SegmentedControl
                          size="md"
                          value={wallpaperPresetValue}
                          onValueChange={applyWallpaperPreset}
                          items={[
                            { value: "normal", label: "Normal" },
                            { value: "gray", label: "Grayscale" },
                            { value: "warm", label: "Warm" },
                            { value: "cool", label: "Cool" },
                            { value: "green", label: "Emerald" }
                          ]}
                        />
                      </div>
                    </div>

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Grayscale Monochrome</div>
                        <div className="setting-desc">Strip color chroma cleanly in BT.709.</div>
                      </div>
                      <Switch
                        checked={settings.WallpaperGrayscale}
                        onCheckedChange={(on) => patchSettings({ WallpaperGrayscale: on })}
                      />
                    </div>

                    <div className="slider-block">
                      <div className="slider-head">
                        <span>Hue Rotation</span>
                        <span className="setting-value-badge">
                          {settings.WallpaperHueDegrees > 0
                            ? `+${Math.round(settings.WallpaperHueDegrees)}°`
                            : `${Math.round(settings.WallpaperHueDegrees)}°`}
                        </span>
                      </div>
                      <div className="hue-bar" />
                      <Slider
                        min={-180}
                        max={180}
                        step={1}
                        disabled={settings.WallpaperGrayscale}
                        value={settings.WallpaperHueDegrees}
                        onValueChange={(v) => patchSettings({ WallpaperHueDegrees: v })}
                      />
                    </div>

                    <div className="grid-3">
                      <div className="slider-block">
                        <div className="slider-head">
                          <span>Saturation</span>
                          <span>
                            {settings.WallpaperGrayscale
                              ? "0%"
                              : `${Math.round(settings.WallpaperSaturationPercent)}%`}
                          </span>
                        </div>
                        <Slider
                          min={0}
                          max={200}
                          step={1}
                          disabled={settings.WallpaperGrayscale}
                          value={settings.WallpaperSaturationPercent}
                          onValueChange={(v) => patchSettings({ WallpaperSaturationPercent: v })}
                        />
                      </div>

                      <div className="slider-block">
                        <div className="slider-head">
                          <span>Brightness</span>
                          <span>{Math.round(settings.WallpaperBrightnessPercent)}%</span>
                        </div>
                        <Slider
                          min={0}
                          max={200}
                          step={1}
                          value={settings.WallpaperBrightnessPercent}
                          onValueChange={(v) => patchSettings({ WallpaperBrightnessPercent: v })}
                        />
                      </div>

                      <div className="slider-block">
                        <div className="slider-head">
                          <span>Contrast</span>
                          <span>{Math.round(settings.WallpaperContrastPercent)}%</span>
                        </div>
                        <Slider
                          min={0}
                          max={200}
                          step={1}
                          value={settings.WallpaperContrastPercent}
                          onValueChange={(v) => patchSettings({ WallpaperContrastPercent: v })}
                        />
                      </div>
                    </div>

                    <div className="grid-3">
                      <div className="slider-block">
                        <div className="slider-head">
                          <span>
                            <span className="rgb-dot" style={{ background: "#EF4444" }} />
                            Red
                          </span>
                          <span>{Math.round(settings.WallpaperRedPercent)}%</span>
                        </div>
                        <Slider
                          min={0}
                          max={200}
                          step={1}
                          value={settings.WallpaperRedPercent}
                          onValueChange={(v) => patchSettings({ WallpaperRedPercent: v })}
                        />
                      </div>

                      <div className="slider-block">
                        <div className="slider-head">
                          <span>
                            <span className="rgb-dot" style={{ background: "#22C55E" }} />
                            Green
                          </span>
                          <span>{Math.round(settings.WallpaperGreenPercent)}%</span>
                        </div>
                        <Slider
                          min={0}
                          max={200}
                          step={1}
                          value={settings.WallpaperGreenPercent}
                          onValueChange={(v) => patchSettings({ WallpaperGreenPercent: v })}
                        />
                      </div>

                      <div className="slider-block">
                        <div className="slider-head">
                          <span>
                            <span className="rgb-dot" style={{ background: "#3B82F6" }} />
                            Blue
                          </span>
                          <span>{Math.round(settings.WallpaperBluePercent)}%</span>
                        </div>
                        <Slider
                          min={0}
                          max={200}
                          step={1}
                          value={settings.WallpaperBluePercent}
                          onValueChange={(v) => patchSettings({ WallpaperBluePercent: v })}
                        />
                      </div>
                    </div>
                  </Glass>
                </>
              )}

              {visibleSections.includes("agents") && (
                <>
                  <div className="section-header-label">AI Agents &amp; Localhost CLI</div>
                  <Glass variant="regular" className="glass-section-card">
                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">AI Coding Agents Monitor</div>
                        <div className="setting-desc">
                          Detect active Claude Code, Codex, Gemini CLI, and Cursor sessions.
                        </div>
                      </div>
                      <Switch
                        checked={settings.MonitorAiAgents}
                        onCheckedChange={(on) => patchSettings({ MonitorAiAgents: on })}
                      />
                    </div>

                    <div className="hairline-sep" />

                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Localhost Status Endpoint</div>
                        <div className="setting-desc">
                          Accept local script &amp; build status badges over HTTP.
                        </div>
                        <div className="endpoint-badge">
                          notch wrap -- npm run build | 127.0.0.1:{settings.LocalServerPort}/api/status
                        </div>
                      </div>
                      <div style={{ display: "flex", alignItems: "center", gap: 10 }}>
                        <Input
                          size="sm"
                          value={String(settings.LocalServerPort)}
                          disabled={!settings.EnableLocalServer}
                          onValueChange={(val) => {
                            const n = parseInt(val.replace(/[^0-9]/g, ""), 10);
                            if (!Number.isNaN(n)) {
                              patchSettings({
                                LocalServerPort: Math.max(1024, Math.min(65535, n))
                              });
                            }
                          }}
                          style={{ width: 84, textAlign: "center" }}
                        />
                        <Stepper
                          size="sm"
                          min={1024}
                          max={65535}
                          step={1}
                          disabled={!settings.EnableLocalServer}
                          value={settings.LocalServerPort}
                          onValueChange={(val) => patchSettings({ LocalServerPort: val })}
                        />
                        <Switch
                          checked={settings.EnableLocalServer}
                          onCheckedChange={(on) => patchSettings({ EnableLocalServer: on })}
                        />
                      </div>
                    </div>
                  </Glass>
                </>
              )}

              {visibleSections.includes("shortcuts") && (
                <>
                  <div className="section-header-label">Keyboard Shortcuts</div>
                  <Glass variant="regular" className="glass-section-card">
                    <div className="setting-row">
                      <div className="setting-copy">
                        <div className="setting-title">Global Hotkeys</div>
                        <div className="setting-desc">
                          Click any shortcut pill and press your desired modifier + key combination.
                        </div>
                      </div>
                      <Button
                        size="sm"
                        variant="glass"
                        onClick={() => postToHost({ type: "resetAllHotkeys" })}
                      >
                        Reset Defaults
                      </Button>
                    </div>

                    <div className="hairline-sep" />

                    {HOTKEY_INFO.map((item) => (
                      <div key={item.action} className="hotkey-row">
                        <div className="setting-copy">
                          <div className="setting-title">{item.title}</div>
                          <div className="setting-desc">{item.desc}</div>
                          {hotkeyCaptureErrors[item.action] && (
                            <div style={{ color: "#FBBF24", fontSize: 11 }}>
                              {hotkeyCaptureErrors[item.action]}
                            </div>
                          )}
                        </div>
                        <button
                          type="button"
                          className="hotkey-capture-btn"
                          onFocus={() => setCapturingAction(item.action)}
                          onBlur={() =>
                            setCapturingAction((cur) => (cur === item.action ? null : cur))
                          }
                          onKeyDown={(e) => handleShortcutKeyDown(item.action, e)}
                        >
                          {capturingAction === item.action
                            ? "Press keys..."
                            : settings.Hotkeys?.[item.action] || "Not set"}
                        </button>
                        <Button
                          size="sm"
                          variant="glass"
                          onClick={() => postToHost({ type: "resetHotkey", action: item.action })}
                        >
                          Default
                        </Button>
                      </div>
                    ))}

                    {hotkeyErrors.length > 0 && (
                      <div className="warning-card">
                        <strong>Some shortcuts could not be registered:</strong>
                        <br />
                        {hotkeyErrors.join(" • ")}
                      </div>
                    )}
                  </Glass>
                </>
              )}
            </div>
          </ScrollArea>
        </SidebarInset>
      </SidebarProvider>
    </div>
  );
}
