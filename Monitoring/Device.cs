using System;
using System.Threading.Tasks;

namespace PeripheralBatteryMonitor.Monitoring;

internal enum DeviceKind { Headset, Mouse, Gamepad, Other }

internal sealed record Device(
    string Id, string Name, string Route, DeviceKind Kind, Func<Task<Reading>> Read,
    object? ReportedValue = null, bool RequiresReading = false, TimeSpan? UpdateInterval = null,
    TimeSpan? KeepLastReadingWithoutResponse = null);
