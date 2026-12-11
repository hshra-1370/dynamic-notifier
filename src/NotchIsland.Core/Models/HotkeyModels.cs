using System.Text.Json.Serialization;

namespace NotchIsland.Core.Models;

/// <summary>
/// Built-in global shortcut actions supported across NotchIsland.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HotkeyAction
{
    ToggleIsland = 1,
    PlayPauseMedia = 2,
    ToggleMicMute = 3,
    ToggleIslandVisibility = 4,
    CaptureScreenshot = 5,
    PickHexColor = 6
}

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0x0000,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008,
    NoRepeat = 0x4000
}

public sealed record HotkeyBinding(
    HotkeyAction Action,
    HotkeyModifiers Modifiers,
    uint VirtualKey,
    string DisplayText);

public static class HotkeyDefaults
{
    public static Dictionary<HotkeyAction, string> CreateDefaultMap() => new()
    {
        [HotkeyAction.ToggleIsland] = "Ctrl+Alt+N",
        [HotkeyAction.PlayPauseMedia] = "Ctrl+Alt+P",
        [HotkeyAction.ToggleMicMute] = "Ctrl+Alt+M",
        [HotkeyAction.ToggleIslandVisibility] = "Ctrl+Alt+H",
        [HotkeyAction.CaptureScreenshot] = "Ctrl+Alt+S",
        [HotkeyAction.PickHexColor] = "Ctrl+Alt+C"
    };

    public static string GetDescription(HotkeyAction action) => action switch
    {
        HotkeyAction.ToggleIsland => "Open or close the island",
        HotkeyAction.PlayPauseMedia => "Play or pause media",
        HotkeyAction.ToggleMicMute => "Mute or unmute microphone globally",
        HotkeyAction.ToggleIslandVisibility => "Show or hide the island",
        HotkeyAction.CaptureScreenshot => "Take screenshot / snip",
        HotkeyAction.PickHexColor => "Pick color under cursor and copy Hex",
        _ => action.ToString()
    };
}
