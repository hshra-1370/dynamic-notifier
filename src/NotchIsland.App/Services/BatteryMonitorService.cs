using NotchIsland.App.Interop;
using NotchIsland.Core.Models;

namespace NotchIsland.App.Services;

/// <summary>
/// Monitors Windows battery & AC power transitions via GetSystemPowerStatus.
/// </summary>
public sealed class BatteryMonitorService
{
    private BatteryStatusInfo? _previous;
    private bool _lowBatteryNotified;

    public event EventHandler<(BatteryStatusInfo Status, string? FlyoutMessage)>? StatusChanged;

    public BatteryStatusInfo Current { get; private set; } = BatteryStatusInfo.Unavailable;

    public BatteryStatusInfo Refresh(bool emitFlyoutOnTransition = true)
    {
        var next = ReadSystemPowerStatus();
        Current = next;

        string? flyout = null;
        if (emitFlyoutOnTransition && _previous is not null && next.HasBattery)
        {
            if (_previous.IsPluggedIn != next.IsPluggedIn)
            {
                flyout = next.IsPluggedIn
                    ? $"Charger connected · {next.ChargePercent}%"
                    : $"On battery · {next.ChargePercent}%";
                if (next.IsPluggedIn)
                {
                    _lowBatteryNotified = false;
                }
            }
            else if (!next.IsPluggedIn && next.ChargePercent <= 20 && !_lowBatteryNotified)
            {
                _lowBatteryNotified = true;
                flyout = $"Low battery · {next.ChargePercent}%";
            }
            else if (next.ChargePercent > 25)
            {
                _lowBatteryNotified = false;
            }
        }

        var changed = _previous is null || _previous != next;
        _previous = next;

        if (changed || flyout is not null)
        {
            StatusChanged?.Invoke(this, (next, flyout));
        }

        return next;
    }

    private static BatteryStatusInfo ReadSystemPowerStatus()
    {
        if (!Win32Native.GetSystemPowerStatus(out var sps))
        {
            return BatteryStatusInfo.Unavailable;
        }

        // BatteryFlag 128 means no system battery; 255 means unknown.
        var hasBattery = (sps.BatteryFlag & 128) == 0 && sps.BatteryFlag != 255 && sps.BatteryLifePercent <= 100;
        if (!hasBattery)
        {
            return BatteryStatusInfo.Unavailable;
        }

        var pluggedIn = sps.ACLineStatus == 1;
        var charging = (sps.BatteryFlag & 8) != 0;
        var powerSaver = sps.SystemStatusFlag == 1;
        TimeSpan? remaining = sps.BatteryLifeTime > 0 ? TimeSpan.FromSeconds(sps.BatteryLifeTime) : null;

        return new BatteryStatusInfo(
            HasBattery: true,
            ChargePercent: sps.BatteryLifePercent,
            IsPluggedIn: pluggedIn,
            IsCharging: charging,
            IsPowerSaver: powerSaver,
            RemainingTime: remaining);
    }
}
