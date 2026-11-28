using System.Collections.Generic;
using PeripheralBatteryMonitor.Monitoring;

namespace PeripheralBatteryMonitor.Devices;

internal interface IBatteryDeviceSource
{
    void Collect(Dictionary<string, Device> devices);
}
