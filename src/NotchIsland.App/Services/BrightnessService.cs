using System.Management;

namespace NotchIsland.App.Services;

/// <summary>
/// Reads and adjusts internal display brightness via WMI (root\WMI) and listens for external brightness changes.
/// </summary>
public sealed class BrightnessService : IDisposable
{
    private ManagementEventWatcher? _watcher;
    private DateTimeOffset _suppressExternalUntil = DateTimeOffset.MinValue;
    private bool _disposed;

    public event EventHandler<int>? ExternalBrightnessChanged;

    public bool IsSupported { get; private set; }

    public int InitializeAndGetPercent()
    {
        var current = GetBrightnessPercent(out var supported);
        IsSupported = supported;

        if (supported && _watcher is null)
        {
            TryStartWatcher();
        }

        return current;
    }

    public int GetBrightnessPercent(out bool supported)
    {
        supported = false;
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            using var results = searcher.Get();
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    supported = true;
                    return Convert.ToInt32(obj["CurrentBrightness"]);
                }
            }
        }
        catch
        {
        }

        return 100;
    }

    public void SetBrightnessPercent(int percent)
    {
        var clamped = (byte)Math.Clamp(percent, 0, 100);
        _suppressExternalUntil = DateTimeOffset.UtcNow.AddMilliseconds(450);

        Task.Run(() =>
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
                using var results = searcher.Get();
                foreach (ManagementObject obj in results)
                {
                    using (obj)
                    {
                        obj.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, clamped });
                        break;
                    }
                }
            }
            catch
            {
            }
        });
    }

    private void TryStartWatcher()
    {
        try
        {
            var scope = new ManagementScope(@"root\WMI");
            var query = new WqlEventQuery("SELECT * FROM WmiMonitorBrightnessEvent");
            _watcher = new ManagementEventWatcher(scope, query);
            _watcher.EventArrived += (_, args) =>
            {
                if (_disposed || DateTimeOffset.UtcNow < _suppressExternalUntil)
                {
                    return;
                }

                try
                {
                    var level = Convert.ToInt32(args.NewEvent["Brightness"]);
                    ExternalBrightnessChanged?.Invoke(this, Math.Clamp(level, 0, 100));
                }
                catch
                {
                }
            };
            _watcher.Start();
        }
        catch
        {
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        if (_watcher is not null)
        {
            try
            {
                _watcher.Stop();
            }
            catch
            {
            }
            _watcher.Dispose();
            _watcher = null;
        }
    }
}
