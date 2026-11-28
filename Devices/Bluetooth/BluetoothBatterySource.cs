using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using PeripheralBatteryMonitor.Monitoring;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace PeripheralBatteryMonitor.Devices.Bluetooth;

internal sealed class BluetoothBatterySource : IBatteryDeviceSource
{
    private const string AepConnected = "System.Devices.Aep.IsConnected";
    private const string AepContainer = "System.Devices.Aep.ContainerId";
    private const string AepCategory = "System.Devices.Aep.Category";
    private const string AepAddress = "System.Devices.Aep.DeviceAddress";
    private const string ContainerConnected = "System.Devices.Connected";
    private const string ContainerCategory = "System.Devices.CategoryIds";
    private const string BatteryProperty = "System.Devices.BatteryLife";

    private readonly Dictionary<string, DeviceInformation> endpoints = [];
    private readonly Dictionary<string, DeviceInformation> containers = [];
    private long? lastClassicCheck;
    private HashSet<ulong>? connectedClassicAddresses;
    private readonly Func<Guid?, string?, Device, Device?> matchBluetoothHid;

    public BluetoothBatterySource(DeviceWatchers watchers, Func<Guid?, string?, Device, Device?> matchBluetoothHid)
    {
        this.matchBluetoothHid = matchBluetoothHid;
        string[] endpointProperties = [AepConnected, AepContainer, AepCategory, AepAddress, BatteryProperty];
        watchers.Watch(() => BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
            endpointProperties, DeviceInformationKind.AssociationEndpoint, endpoints, "ble:");
        watchers.Watch(() => BluetoothDevice.GetDeviceSelectorFromPairingState(true),
            endpointProperties, DeviceInformationKind.AssociationEndpoint, endpoints, "classic:");
        watchers.Watch(() => "System.Devices.Connected:=System.StructuredQueryType.Boolean#True",
            [ContainerConnected, ContainerCategory, BatteryProperty], DeviceInformationKind.DeviceContainer, containers);
    }

    public void Collect(Dictionary<string, Device> devices)
    {
        if ((lastClassicCheck is not { } check || Stopwatch.GetElapsedTime(check) >= TimeSpan.FromSeconds(2))
            && endpoints.Keys.Any(id => id.StartsWith("classic:", StringComparison.Ordinal)))
        {
            lastClassicCheck = Stopwatch.GetTimestamp();
            connectedClassicAddresses = BluetoothClassicConnections.ReadConnectedAddresses();
        }

        var byContainer = new Dictionary<Guid, DeviceInformation>();
        foreach (var info in containers.Values)
        {
            if (Guid.TryParse(info.Id, out Guid containerId))
                byContainer[containerId] = info;
        }

        var bluetoothContainers = new HashSet<Guid>();
        foreach (var group in endpoints.GroupBy(pair => FindContainerId(pair.Value)?.ToString("D") ?? pair.Key))
        {
            Guid? containerId = FindContainerId(group.First().Value);
            DeviceInformation? container = null;
            if (containerId is Guid guid)
            {
                bluetoothContainers.Add(guid);
                byContainer.TryGetValue(guid, out container);
            }

            var active = group.Where(IsConnected).ToArray();
            if (active.Length == 0)
                continue;

            var endpoint = active.FirstOrDefault(pair => pair.Key.StartsWith("ble:", StringComparison.Ordinal), active[0]);
            bool le = endpoint.Key.StartsWith("ble:", StringComparison.Ordinal);
            var info = endpoint.Value;
            string id = endpoint.Key;
            string name = NameOf(info, "Bluetooth 機器");
            int? reported = BatteryPercent(info)
                ?? active.Select(pair => BatteryPercent(pair.Value)).FirstOrDefault(value => value.HasValue)
                ?? (container is null ? null : BatteryPercent(container));
            string route = le ? "Bluetooth LE" : "Bluetooth Classic";
            var kind = GetKind(container ?? info, name);
            string? address = GetProperty(info, AepAddress) as string;
            string endpointId = info.Id;
            var device = new Device(id, name, route, kind,
                () => BluetoothBatteryReader.ReadAsync(endpointId, le, reported, containerId, address), reported);
            if (le)
                device = matchBluetoothHid(containerId, address, device) ?? device;
            devices[device.Id] = device;
        }

        foreach (var info in containers.Values)
        {
            if (GetProperty(info, ContainerConnected) is not true || BatteryPercent(info) is not int value
                || (Guid.TryParse(info.Id, out Guid id) && bluetoothContainers.Contains(id)))
                continue;

            string name = NameOf(info, "Windows の周辺機器");
            string key = "windows:" + info.Id;
            var device = new Device(key, name, "Windows のデバイス", GetKind(info, name),
                () => Task.FromResult(BluetoothBatteryReader.WindowsProperty(value)), value);
            if (Guid.TryParse(info.Id, out Guid guid))
                device = matchBluetoothHid(guid, null, device) ?? device;
            devices[device.Id] = device;
        }
    }

    private bool IsConnected(KeyValuePair<string, DeviceInformation> endpoint)
    {
        if (endpoint.Key.StartsWith("classic:", StringComparison.Ordinal) && connectedClassicAddresses is not null
            && BluetoothClassicConnections.TryParseAddress(GetProperty(endpoint.Value, AepAddress) as string, out ulong address))
            return connectedClassicAddresses.Contains(address);

        return GetProperty(endpoint.Value, AepConnected) is true;
    }

    private static object? GetProperty(DeviceInformation info, string key) =>
        info.Properties.TryGetValue(key, out var value) ? value : null;

    private static Guid? FindContainerId(DeviceInformation info) =>
        GetProperty(info, AepContainer) is Guid guid && guid != Guid.Empty ? guid : null;

    private static int? BatteryPercent(DeviceInformation info) =>
        GetProperty(info, BatteryProperty) is byte and <= 100 and var percent ? percent : null;

    private static string NameOf(DeviceInformation info, string fallback) =>
        string.IsNullOrWhiteSpace(info.Name) ? fallback : info.Name;

    private static DeviceKind GetKind(DeviceInformation info, string name)
    {
        var categories = GetProperty(info, ContainerCategory) as IEnumerable<string>
            ?? GetProperty(info, AepCategory) as IEnumerable<string> ?? [];
        string label = string.Join(" ", categories.Prepend(name));
        if (label.Contains("mouse", StringComparison.OrdinalIgnoreCase) || label.Contains("trackball", StringComparison.OrdinalIgnoreCase)
            || label.Contains("M575", StringComparison.OrdinalIgnoreCase) || label.Contains("マウス"))
            return DeviceKind.Mouse;
        if (label.Contains("headphone", StringComparison.OrdinalIgnoreCase) || label.Contains("headset", StringComparison.OrdinalIgnoreCase)
            || label.Contains("buds", StringComparison.OrdinalIgnoreCase) || label.Contains("WF-G700N", StringComparison.OrdinalIgnoreCase)
            || label.Contains("ヘッド") || label.Contains("イヤホン"))
            return DeviceKind.Headset;
        if (label.Contains("controller", StringComparison.OrdinalIgnoreCase) || label.Contains("gamepad", StringComparison.OrdinalIgnoreCase)
            || label.Contains("Input.Gaming", StringComparison.OrdinalIgnoreCase) || label.Contains("コントローラ"))
            return DeviceKind.Gamepad;
        return DeviceKind.Other;
    }
}
