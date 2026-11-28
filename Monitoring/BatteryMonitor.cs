using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace PeripheralBatteryMonitor.Monitoring;

internal sealed class BatteryMonitor(TimeProvider? timeProvider = null)
{
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);
    private readonly Dictionary<string, Entry> entries = [];
    private readonly Dictionary<string, PendingRead> pending = [];
    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;

    public IReadOnlyList<DeviceStatus> Statuses { get; private set; } = [];

    public void Refresh(bool invalidate = false)
    {
        foreach (var entry in entries.Values)
        {
            entry.Requested = true;
            if (invalidate)
                entry.Generation++;
        }
    }

    public void Tick(IReadOnlyDictionary<string, Device> devices)
    {
        long timestamp = time.GetTimestamp();
        var now = time.GetLocalNow();

        foreach (string id in entries.Keys.Where(id => !devices.ContainsKey(id)).ToArray())
            entries.Remove(id);

        foreach (var (id, device) in devices)
        {
            if (!entries.TryGetValue(id, out var entry))
            {
                entries.Add(id, new Entry(device));
                continue;
            }

            if (!Equals(entry.Status.Device.ReportedValue, device.ReportedValue))
                entry.Requested = true;

            entry.Status.Device = device;
        }

        foreach (var (id, read) in pending.ToArray())
        {
            bool current = entries.TryGetValue(id, out var entry) && ReferenceEquals(entry, read.Entry)
                && entry.Generation == read.Generation;
            if (read.Task.IsCompleted)
            {
                pending.Remove(id);
                if (current && !read.TimedOut)
                    read.Entry.Status.Apply(read.Task.GetAwaiter().GetResult(), now);
            }
            else if (!read.TimedOut && time.GetElapsedTime(read.Started, timestamp) >= ReadTimeout)
            {
                read.TimedOut = true;
                if (current)
                    read.Entry.Status.Apply(read.Entry.Status.Device.KeepLastReadingWithoutResponse is null
                        ? Reading.TimedOut : Reading.NoResponse, now);
            }
        }

        foreach (var (id, entry) in entries)
        {
            if (pending.ContainsKey(id))
                continue;

            var device = entry.Status.Device;
            var interval = device.UpdateInterval ?? UpdateInterval;
            bool due = entry.LastStarted is not { } started || time.GetElapsedTime(started, timestamp) >= interval;
            if (!entry.Requested && !due)
                continue;

            entry.Requested = false;
            entry.LastStarted = timestamp;
            var read = ReadSafely(device);
            if (read.IsCompleted)
                entry.Status.Apply(read.GetAwaiter().GetResult(), now);
            else
                pending.Add(id, new PendingRead(entry, entry.Generation, timestamp, read));
        }

        Statuses = entries.Values.Select(entry => entry.Status).Where(status => status.IsVisible(now))
            .OrderBy(status => status.Device.Kind).ThenBy(status => status.Device.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(status => status.Device.Id, StringComparer.Ordinal).ToArray();
    }

    private static async Task<Reading> ReadSafely(Device device)
    {
        try
        {
            return await device.Read().ConfigureAwait(false);
        }
        catch (UnauthorizedAccessException ex)
        {
            Debug.WriteLine(ex);
            return new Reading(BatteryState.Denied);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return new Reading(BatteryState.Failed, Detail: $"取得エラー (0x{ex.HResult:X8})");
        }
    }

    private sealed class Entry(Device device)
    {
        public DeviceStatus Status { get; } = new(device);
        public bool Requested { get; set; } = true;
        public int Generation { get; set; }
        public long? LastStarted { get; set; }
    }

    private sealed class PendingRead(Entry entry, int generation, long started, Task<Reading> task)
    {
        public Entry Entry { get; } = entry;
        public int Generation { get; } = generation;
        public long Started { get; } = started;
        public Task<Reading> Task { get; } = task;
        public bool TimedOut { get; set; }
    }
}
