export type IslandShape = "Island" | "Notch";
export type IslandTheme = "LiquidGlass" | "PureBlack";

export type HotkeyAction =
  | "ToggleIsland"
  | "PlayPauseMedia"
  | "ToggleMicMute"
  | "ToggleIslandVisibility"
  | "CaptureScreenshot"
  | "PickHexColor";

export interface IslandSettingsDto {
  Shape: IslandShape;
  IslandTopOffsetDip: number;
  Theme: IslandTheme;
  GlassOpacityPercent: number;
  GlassBlurPercent: number;
  FontFamily: string;
  FontSize: number;
  ExpandOnHover: boolean;
  HoverOpenDelayMs: number;
  HoverCloseDelayMs: number;
  AnimationSpeedMultiplier: number;
  ShowLyricsByDefault: boolean;
  HideWhenFullscreen: boolean;
  ShowOnlyOnDesktop: boolean;
  TopEdgeRevealSeconds: number;
  ScalePercent: number;
  SaveClipboardHistory: boolean;
  MaxClipboardItems: number;
  ShowSystemFlyouts: boolean;
  ShowPrivacyDots: boolean;
  ShowQuickControlsBrightness: boolean;
  ShowQuickControlsPowerModes: boolean;
  SuppressNativeVolumeFlyout: boolean;
  ShowSystemNotifications: boolean;
  SuppressDefaultNotificationBanners: boolean;
  RedirectExternalNotificationPopups: boolean;
  EnableLocalServer: boolean;
  LocalServerPort: number;
  MonitorAiAgents: boolean;
  EnableVideoWallpaper: boolean;
  VideoWallpaperPath: string;
  MuteVideoWallpaper: boolean;
  WallpaperGrayscale: boolean;
  WallpaperHueDegrees: number;
  WallpaperSaturationPercent: number;
  WallpaperBrightnessPercent: number;
  WallpaperContrastPercent: number;
  WallpaperRedPercent: number;
  WallpaperGreenPercent: number;
  WallpaperBluePercent: number;
  Hotkeys: Record<HotkeyAction, string>;
}

export interface HostBridgePayload {
  type: "state";
  settings: IslandSettingsDto;
  fontFamilies: string[];
  startWithWindows: boolean;
  settingsPath: string;
  clipboardPath: string;
  hotkeyErrors: string[];
}

export type SettingsSection =
  | "appearance"
  | "behavior"
  | "notifications"
  | "privacy"
  | "wallpaper"
  | "agents"
  | "shortcuts";

declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage: (msg: unknown) => void;
        addEventListener: (
          type: "message",
          listener: (event: { data: HostBridgePayload }) => void
        ) => void;
        removeEventListener: (
          type: "message",
          listener: (event: { data: HostBridgePayload }) => void
        ) => void;
      };
    };
  }
}
