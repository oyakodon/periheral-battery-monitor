using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Threading;
using Windows.Devices.Enumeration;

namespace PeripheralBatteryMonitor.Devices;

internal sealed class DeviceWatchers(Dispatcher dispatcher) : IDisposable
{
    private readonly List<DeviceWatcher> watchers = [];
    private readonly HashSet<DeviceWatcher> readyWatchers = [];
    private bool disposed;

    public bool Ready => readyWatchers.Count == watchers.Count;
    public bool DiscoveryFailed { get; private set; }
    public event Action? Changed;

    public void Watch(Func<string> selector, string[] properties, DeviceInformationKind kind,
        Dictionary<string, DeviceInformation> results, string prefix = "")
    {
        try
        {
            var watcher = DeviceInformation.CreateWatcher(selector(), properties, kind);
            watcher.Added += (_, info) => Post(() => results[prefix + info.Id] = info);
            watcher.Updated += (_, update) => Post(() =>
            {
                if (results.TryGetValue(prefix + update.Id, out var info))
                    info.Update(update);
            });
            watcher.Removed += (_, update) => Post(() => results.Remove(prefix + update.Id));
            watcher.EnumerationCompleted += (_, _) => Post(() => readyWatchers.Add(watcher));
            watcher.Stopped += (_, _) => Post(() =>
            {
                DiscoveryFailed = true;
                foreach (string id in results.Keys.Where(id => id.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
                    results.Remove(id);
                readyWatchers.Add(watcher);
            });
            watcher.Start();
            watchers.Add(watcher);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            DiscoveryFailed = true;
        }
    }

    public void Post(Action action) => dispatcher.BeginInvoke(() =>
    {
        if (disposed)
            return;
        action();
        Changed?.Invoke();
    });

    public void Dispose()
    {
        disposed = true;
        foreach (var watcher in watchers)
        {
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                watcher.Stop();
        }
    }
}
