namespace NotchIsland.Core.Models;

public enum FlyoutKind
{
    Toast = 0,
    Volume = 1,
    Brightness = 2,
    Battery = 3,
    MicMute = 4
}

public sealed record BatteryStatusInfo(
    bool HasBattery,
    int ChargePercent,
    bool IsPluggedIn,
    bool IsCharging,
    bool IsPowerSaver,
    TimeSpan? RemainingTime)
{
    public static BatteryStatusInfo Unavailable { get; } = new(false, 100, true, false, false, null);
}

public sealed record PrivacyStatusInfo(
    bool IsMicInUse,
    bool IsCameraInUse,
    bool IsScreenCaptureInUse,
    IReadOnlyList<string> MicApps,
    IReadOnlyList<string> CameraApps,
    IReadOnlyList<string> ScreenApps,
    TimeSpan CallDuration)
{
    public static PrivacyStatusInfo Idle { get; } = new(
        false, false, false,
        Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
        TimeSpan.Zero);

    public bool AnyActive => IsMicInUse || IsCameraInUse || IsScreenCaptureInUse;
}
