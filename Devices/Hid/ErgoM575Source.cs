using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using PeripheralBatteryMonitor.Devices.Bluetooth;
using PeripheralBatteryMonitor.Monitoring;
using Windows.Devices.Enumeration;

namespace PeripheralBatteryMonitor.Devices.Hid;

internal sealed class ErgoM575Source : IBatteryDeviceSource
{
    private const string InterfaceContainer = "System.Devices.ContainerId";
    private const string M575BluetoothPrefix = "m575:ble:";
    private readonly Dictionary<string, DeviceInformation> m575Interfaces = [];

    public ErgoM575Source(DeviceWatchers watchers)
    {
        watchers.Watch(() => ErgoM575.BluetoothSelector, [InterfaceContainer],
            DeviceInformationKind.DeviceInterface, m575Interfaces, M575BluetoothPrefix);
        foreach (ushort product in new ushort[] { 0xC52B, 0xC532 })
            watchers.Watch(() => ErgoM575.ReceiverSelector(product), [],
                DeviceInformationKind.DeviceInterface, m575Interfaces, $"m575:unifying:{product:X4}:");
    }

    public void Collect(Dictionary<string, Device> devices)
    {
        foreach (var (id, info) in m575Interfaces)
        {
            if (devices.ContainsKey(id))
                continue;

            bool bluetooth = id.StartsWith(M575BluetoothPrefix, StringComparison.Ordinal);
            string route = bluetooth ? "Bluetooth LE · HID++" : "Unifying USB レシーバー";
            devices[id] = new Device(id, ErgoM575.Name, route, DeviceKind.Mouse,
                () => ErgoM575.ReadAsync(info.Id, bluetooth), RequiresReading: true, UpdateInterval: TimeSpan.FromSeconds(15),
                KeepLastReadingWithoutResponse: ErgoM575.KeepLastReading);
        }
    }

    public Device? MatchBluetooth(Guid? containerId, string? address, Device fallback)
    {
        if (FindBluetoothInterface(containerId, address) is not { } hid)
            return null;

        return new Device(hid.Key, ErgoM575.Name, "Bluetooth LE", DeviceKind.Mouse,
            () => ReadWithFallbackAsync(hid.Value.Id, fallback.Read), fallback.ReportedValue,
            KeepLastReadingWithoutResponse: ErgoM575.KeepLastReading);
    }

    private KeyValuePair<string, DeviceInformation>? FindBluetoothInterface(Guid? containerId, string? address)
    {
        string? addressInPath = BluetoothClassicConnections.TryParseAddress(address, out ulong parsed)
            ? "_" + parsed.ToString("X12", CultureInfo.InvariantCulture) + "&" : null;
        foreach (var item in m575Interfaces)
        {
            if (!item.Key.StartsWith(M575BluetoothPrefix, StringComparison.Ordinal))
                continue;

            bool sameContainer = containerId is Guid guid && item.Value.Properties.TryGetValue(InterfaceContainer, out var value)
                && value is Guid hidContainer && guid == hidContainer;
            bool sameAddress = addressInPath is not null && item.Value.Id.Contains(addressInPath, StringComparison.OrdinalIgnoreCase);
            if (sameContainer || sameAddress)
                return item;
        }

        return null;
    }

    private static async Task<Reading> ReadWithFallbackAsync(string path, Func<Task<Reading>> fallback)
    {
        Reading? hidReading = null;
        try
        {
            hidReading = await ErgoM575.ReadAsync(path, bluetooth: true);
            if (hidReading.State == BatteryState.Level)
                return hidReading;
        }
        catch (Exception ex) when (ex is IOException or Win32Exception)
        {
            Debug.WriteLine(ex);
        }

        var alternate = await fallback();
        return alternate.State != BatteryState.Level && hidReading?.State == BatteryState.NoResponse ? hidReading : alternate;
    }
}
