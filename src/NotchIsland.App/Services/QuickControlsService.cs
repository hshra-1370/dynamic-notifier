using System.Diagnostics;
using System.Runtime.InteropServices;
using NotchIsland.App.Interop;
using Windows.Devices.Radios;

namespace NotchIsland.App.Services;

public enum PowerProfilePreset
{
    Battery = 0,
    Balanced = 1,
    Performance = 2
}

/// <summary>
/// Manages Control Center toggles: Wi-Fi and Bluetooth radios, display Night Light LUT,
/// and Windows Power Schemes (Battery / Balanced / Performance).
/// </summary>
public sealed class QuickControlsService : IDisposable
{
    private static readonly Guid PowerSaverGuid = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    private static readonly Guid BalancedGuid = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Guid HighPerformanceGuid = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    private static readonly Guid UltimatePerformanceGuid = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

    private Radio? _wifiRadio;
    private Radio? _bluetoothRadio;
    private ushort[]? _savedGammaRamp;
    private bool _nightLightOn;
    private bool _radiosInitialized;
    private bool _disposed;

    public bool HasWifi { get; private set; }
    public bool IsWifiOn { get; private set; }
    public bool HasBluetooth { get; private set; }
    public bool IsBluetoothOn { get; private set; }
    public bool IsNightLightOn => _nightLightOn;
    public PowerProfilePreset ActivePowerPreset { get; private set; } = PowerProfilePreset.Balanced;

    public event EventHandler? StateChanged;

    public async Task InitializeAsync()
    {
        ActivePowerPreset = ReadActivePowerPreset();
        await RefreshRadiosAsync();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RefreshPowerPreset()
    {
        ActivePowerPreset = ReadActivePowerPreset();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task RefreshRadiosAsync()
    {
        try
        {
            if (!_radiosInitialized)
            {
                _radiosInitialized = true;
                await Radio.RequestAccessAsync();
            }

            var radios = await Radio.GetRadiosAsync();
            var wifi = radios.FirstOrDefault(static r => r.Kind == RadioKind.WiFi);
            var bt = radios.FirstOrDefault(static r => r.Kind == RadioKind.Bluetooth);

            if (!ReferenceEquals(_wifiRadio, wifi))
            {
                if (_wifiRadio is not null) _wifiRadio.StateChanged -= OnRadioStateChanged;
                _wifiRadio = wifi;
                if (_wifiRadio is not null) _wifiRadio.StateChanged += OnRadioStateChanged;
            }

            if (!ReferenceEquals(_bluetoothRadio, bt))
            {
                if (_bluetoothRadio is not null) _bluetoothRadio.StateChanged -= OnRadioStateChanged;
                _bluetoothRadio = bt;
                if (_bluetoothRadio is not null) _bluetoothRadio.StateChanged += OnRadioStateChanged;
            }

            HasWifi = _wifiRadio is not null;
            IsWifiOn = _wifiRadio?.State == RadioState.On;
            HasBluetooth = _bluetoothRadio is not null;
            IsBluetoothOn = _bluetoothRadio?.State == RadioState.On;
        }
        catch
        {
        }
    }

    public async Task<bool> ToggleWifiAsync()
    {
        if (!_radiosInitialized || _wifiRadio is null)
        {
            await RefreshRadiosAsync();
        }
        if (_wifiRadio is null)
        {
            return false;
        }

        try
        {
            var next = _wifiRadio.State == RadioState.On ? RadioState.Off : RadioState.On;
            var access = await _wifiRadio.SetStateAsync(next);
            IsWifiOn = _wifiRadio.State == RadioState.On || (access == RadioAccessStatus.Allowed && next == RadioState.On);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return access == RadioAccessStatus.Allowed;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> ToggleBluetoothAsync()
    {
        if (!_radiosInitialized || _bluetoothRadio is null)
        {
            await RefreshRadiosAsync();
        }
        if (_bluetoothRadio is null)
        {
            return false;
        }

        try
        {
            var next = _bluetoothRadio.State == RadioState.On ? RadioState.Off : RadioState.On;
            var access = await _bluetoothRadio.SetStateAsync(next);
            IsBluetoothOn = _bluetoothRadio.State == RadioState.On || (access == RadioAccessStatus.Allowed && next == RadioState.On);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return access == RadioAccessStatus.Allowed;
        }
        catch
        {
            return false;
        }
    }

    public bool ToggleNightLight()
    {
        _nightLightOn = !_nightLightOn;
        ApplyNightLightGamma(_nightLightOn);
        StateChanged?.Invoke(this, EventArgs.Empty);
        return _nightLightOn;
    }

    public bool SetPowerPreset(PowerProfilePreset preset)
    {
        try
        {
            var target = preset switch
            {
                PowerProfilePreset.Battery => PowerSaverGuid,
                PowerProfilePreset.Performance => TryActivateGuid(UltimatePerformanceGuid) ? UltimatePerformanceGuid : HighPerformanceGuid,
                _ => BalancedGuid
            };

            var ok = preset == PowerProfilePreset.Performance && target == UltimatePerformanceGuid
                ? true
                : TryActivateGuid(target);

            if (!ok && preset == PowerProfilePreset.Performance)
            {
                ok = TryActivateGuid(HighPerformanceGuid);
            }

            if (ok)
            {
                ActivePowerPreset = preset;
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
            return ok;
        }
        catch
        {
            return false;
        }
    }

    private void OnRadioStateChanged(Radio sender, object args)
    {
        HasWifi = _wifiRadio is not null;
        IsWifiOn = _wifiRadio?.State == RadioState.On;
        HasBluetooth = _bluetoothRadio is not null;
        IsBluetoothOn = _bluetoothRadio?.State == RadioState.On;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private static PowerProfilePreset ReadActivePowerPreset()
    {
        try
        {
            if (Win32Native.PowerGetActiveScheme(IntPtr.Zero, out var guidPtr) == 0 && guidPtr != IntPtr.Zero)
            {
                try
                {
                    var guid = Marshal.PtrToStructure<Guid>(guidPtr);
                    if (guid == PowerSaverGuid) return PowerProfilePreset.Battery;
                    if (guid == HighPerformanceGuid || guid == UltimatePerformanceGuid) return PowerProfilePreset.Performance;
                    return PowerProfilePreset.Balanced;
                }
                finally
                {
                    Win32Native.LocalFree(guidPtr);
                }
            }
        }
        catch
        {
        }
        return PowerProfilePreset.Balanced;
    }

    private static bool TryActivateGuid(Guid schemeGuid)
    {
        var copy = schemeGuid;
        if (Win32Native.PowerSetActiveScheme(IntPtr.Zero, ref copy) == 0)
        {
            return true;
        }

        // Fallback via built-in powercfg if plan isn't yet created/active
        try
        {
            var psi = new ProcessStartInfo("powercfg", $"/setactive {schemeGuid:D}")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit(1500);
            return proc?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private void ApplyNightLightGamma(bool enable)
    {
        var hdc = Win32Native.GetDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero)
        {
            return;
        }

        try
        {
            if (enable)
            {
                if (_savedGammaRamp is null)
                {
                    var current = new ushort[768];
                    if (Win32Native.GetDeviceGammaRamp(hdc, current))
                    {
                        _savedGammaRamp = current;
                    }
                }

                var warm = new ushort[768];
                for (var i = 0; i < 256; i++)
                {
                    var baseVal = i * 256;
                    warm[i] = (ushort)Math.Clamp(baseVal, 0, 65535);                 // Red 1.00
                    warm[256 + i] = (ushort)Math.Clamp((int)(baseVal * 0.78), 0, 65535); // Green 0.78
                    warm[512 + i] = (ushort)Math.Clamp((int)(baseVal * 0.52), 0, 65535); // Blue 0.52 (~3800K warm)
                }
                Win32Native.SetDeviceGammaRamp(hdc, warm);
            }
            else if (_savedGammaRamp is not null)
            {
                Win32Native.SetDeviceGammaRamp(hdc, _savedGammaRamp);
            }
        }
        catch
        {
        }
        finally
        {
            Win32Native.ReleaseDC(IntPtr.Zero, hdc);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        if (_nightLightOn)
        {
            _nightLightOn = false;
            ApplyNightLightGamma(false);
        }

        if (_wifiRadio is not null) _wifiRadio.StateChanged -= OnRadioStateChanged;
        if (_bluetoothRadio is not null) _bluetoothRadio.StateChanged -= OnRadioStateChanged;
    }
}
