using System;
using System.Collections.Generic;
using PeripheralBatteryMonitor.Monitoring;
using Windows.Devices.Enumeration;

namespace PeripheralBatteryMonitor.Devices.Hid;

internal sealed class InzoneBudsSource : IBatteryDeviceSource
{
    private readonly Dictionary<string, DeviceInformation> interfaces = [];

    public InzoneBudsSource(DeviceWatchers watchers)
    {
        watchers.Watch(() => InzoneBuds.Selector, [], DeviceInformationKind.DeviceInterface, interfaces);
    }

    public void Collect(Dictionary<string, Device> devices)
    {
        foreach (string path in interfaces.Keys)
        {
            string id = "inzone:" + path;
            devices[id] = new Device(id, "INZONE Buds", "USB ドングル", DeviceKind.Headset,
                () => InzoneBuds.ReadAsync(path), RequiresReading: true, UpdateInterval: TimeSpan.FromSeconds(10));
        }
    }
}
