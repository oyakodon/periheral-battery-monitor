using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PeripheralBatteryMonitor.Monitoring;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace PeripheralBatteryMonitor.Devices.Bluetooth;

internal static class BluetoothBatteryReader
{
    public static Reading WindowsProperty(int percent) => Reading.Percent(percent, "Windows が報告した残量");

    public static Task<Reading> ReadAsync(string id, bool le, int? reported, Guid? containerId, string? address)
    {
        int? percent = reported ?? WindowsBluetoothBattery.TryRead(containerId, address);
        if (percent is int value)
            return Task.FromResult(WindowsProperty(value));

        return le ? ReadBleAsync(id) : Task.FromResult(new Reading(BatteryState.Unsupported));
    }

    private static async Task<Reading> ReadBleAsync(string id)
    {
        using var device = await BluetoothLEDevice.FromIdAsync(id);
        if (device is null)
            return new Reading(BatteryState.Denied);

        var result = await device.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Cached);
        try
        {
            if (result.Status != GattCommunicationStatus.Success)
                return GattFailure(result.Status);

            var levels = new List<byte>();
            Reading? failure = null;
            foreach (var service in result.Services)
            {
                var characteristics = await service.GetCharacteristicsForUuidAsync(
                    GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Cached);
                if (characteristics.Status != GattCommunicationStatus.Success)
                {
                    failure = GattFailure(characteristics.Status);
                    continue;
                }

                foreach (var characteristic in characteristics.Characteristics)
                {
                    if (!characteristic.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read))
                        continue;

                    var value = await characteristic.ReadValueAsync(BluetoothCacheMode.Uncached);
                    if (value.Status != GattCommunicationStatus.Success)
                    {
                        failure = GattFailure(value.Status);
                        continue;
                    }

                    using var reader = DataReader.FromBuffer(value.Value);
                    if (reader.UnconsumedBufferLength == 1 && reader.ReadByte() is <= 100 and var percent)
                        levels.Add(percent);
                    else
                        failure = new Reading(BatteryState.Failed, Detail: "Battery Level の応答が仕様範囲外です。");
                }
            }

            if (levels.Count == 0)
                return failure ?? new Reading(BatteryState.Unsupported);

            return Reading.Percent(levels.Min(), levels.Count > 1 ? "取得できた Bluetooth バッテリーの最小値" : null);
        }
        finally
        {
            foreach (var service in result.Services)
                service.Dispose();
        }
    }

    private static Reading GattFailure(GattCommunicationStatus status) => status == GattCommunicationStatus.AccessDenied
        ? new Reading(BatteryState.Denied)
        : new Reading(BatteryState.Failed, Detail: $"Bluetooth GATT ({status})");
}
