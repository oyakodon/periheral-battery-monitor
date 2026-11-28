using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PeripheralBatteryMonitor.Monitoring;
using Windows.Devices.HumanInterfaceDevice;

namespace PeripheralBatteryMonitor.Devices.Hid;

internal static class ErgoM575
{
    private const ushort LogitechVendor = 0x046D;
    private const ushort BluetoothProduct = 0xB027;
    private const ushort WirelessProduct = 0x4096;
    private const ushort DeviceInformation = 0x0003;
    private const ushort UnifiedBattery = 0x1004;
    private const byte LongReport = 0x11;
    private const int ReportSize = 20;
    private const byte DirectDevice = 0xFF;

    public const string Name = "ERGO M575";
    public static readonly TimeSpan KeepLastReading = TimeSpan.FromMinutes(15);

    public static string BluetoothSelector => HidDevice.GetDeviceSelector(0xFF43, 0x0202, LogitechVendor, BluetoothProduct);
    public static string ReceiverSelector(ushort product) => HidDevice.GetDeviceSelector(0xFF00, 0x0002, LogitechVendor, product);

    public static async Task<Reading> ReadAsync(string path, bool bluetooth)
    {
        using var handle = WindowsHid.OpenReadWrite(path);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            return error switch
            {
                2 or 6 or 1167 => Reading.Disconnected,
                5 or 32 => new Reading(BatteryState.Denied),
                _ => throw new Win32Exception(error)
            };
        }

        using var stream = new FileStream(handle, FileAccess.ReadWrite, bufferSize: 1, isAsync: true);
        var channel = new HidppChannel(stream, bluetooth);
        if (bluetooth)
            return await ReadBatteryAsync(channel, DirectDevice).ConfigureAwait(false);

        for (byte slot = 1; slot <= 6; slot++)
        {
            byte? feature = await channel.GetFeatureAsync(slot, DeviceInformation).ConfigureAwait(false);
            if (feature is not byte featureIndex || featureIndex == 0)
                continue;

            var identity = await channel.ExchangeAsync(slot, featureIndex, function: 0).ConfigureAwait(false);
            if (identity is not null && IsErgoM575(identity))
            {
                var reading = await ReadBatteryAsync(channel, slot).ConfigureAwait(false);
                if (reading.State == BatteryState.Level)
                    return reading;
            }
        }

        return Reading.NoResponse;
    }

    private static async Task<Reading> ReadBatteryAsync(HidppChannel channel, byte slot)
    {
        byte? feature = await channel.GetFeatureAsync(slot, UnifiedBattery).ConfigureAwait(false);
        if (feature is not byte featureIndex)
            return Reading.NoResponse;
        if (featureIndex == 0)
            return new Reading(BatteryState.Unsupported);

        var response = await channel.ExchangeAsync(slot, featureIndex, function: 1).ConfigureAwait(false);
        if (response is null)
            return Reading.NoResponse;

        bool supportsPercentage = false;
        if (response[4] == 0)
        {
            const byte stateOfCharge = 0x02;
            var capabilities = await channel.ExchangeAsync(slot, featureIndex, function: 0).ConfigureAwait(false);
            supportsPercentage = capabilities is not null && (capabilities[5] & stateOfCharge) != 0;
        }
        return ParseBattery(response[4], response[5], supportsPercentage);
    }

    internal static bool IsErgoM575(ReadOnlySpan<byte> identity)
    {
        if (identity.Length < 17)
            return false;

        int transportFlags = identity[10];
        int offset = 11;
        for (int transport = 1; transport <= 8 && offset < 17; transport <<= 1)
        {
            if ((transportFlags & transport) == 0)
                continue;

            ushort product = BinaryPrimitives.ReadUInt16BigEndian(identity.Slice(offset, 2));
            if ((transport == 2 && product == BluetoothProduct) || (transport == 4 && product == WirelessProduct))
                return true;
            offset += 2;
        }
        return false;
    }

    internal static Reading ParseBattery(byte charge, byte level, bool supportsPercentage)
    {
        const string source = "HID++ が報告した電池残量";
        if (charge <= 100 && (charge != 0 || supportsPercentage))
            return Reading.Percent(charge, source);

        if (charge is 0 or 0xFF)
        {
            string? label = level switch
            {
                8 => "満",
                4 => "中",
                2 => "低",
                1 => "僅少",
                _ => null
            };
            if (label is not null)
                return new Reading(BatteryState.Level, label, source);
        }

        return new Reading(BatteryState.Unsupported, Detail: "残量の有効な報告値がありません。");
    }

    // HID++ のロングレポートとソフトウェア ID の仕様は Logitech の cpg-docs を参照。
    internal static byte[] CreateRequest(byte device, byte feature, byte function, byte softwareId, ushort arguments)
    {
        var request = new byte[ReportSize];
        request[0] = LongReport;
        request[1] = device;
        request[2] = feature;
        request[3] = (byte)((function << 4) | softwareId);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(4, 2), arguments);
        return request;
    }

    internal static bool MatchesReply(ReadOnlySpan<byte> report, ReadOnlySpan<byte> request, bool bluetooth) =>
        report.Length == ReportSize && report[0] == LongReport &&
        (report[1] == request[1] || (bluetooth && report[1] == 0)) &&
        report[2] == request[2] && report[3] == request[3];

    private sealed class HidppChannel(FileStream stream, bool bluetooth)
    {
        private byte nextSoftwareId = (byte)RandomNumberGenerator.GetInt32(8, 16);
        private readonly TimeSpan timeout = TimeSpan.FromMilliseconds(bluetooth ? 950 : 450);

        public async Task<byte?> GetFeatureAsync(byte device, ushort feature)
        {
            var reply = await ExchangeAsync(device, feature: 0, function: 0, arguments: feature).ConfigureAwait(false);
            return reply is null ? null : reply[4];
        }

        public async Task<byte[]?> ExchangeAsync(byte device, byte feature, byte function, ushort arguments = 0)
        {
            var request = CreateRequest(device, feature, function, nextSoftwareId, arguments);
            nextSoftwareId = nextSoftwareId == 15 ? (byte)8 : (byte)(nextSoftwareId + 1);
            var report = new byte[ReportSize];
            using var deadline = new CancellationTokenSource(timeout);

            try
            {
                await stream.WriteAsync(request, deadline.Token).ConfigureAwait(false);
                while (true)
                {
                    int count = await stream.ReadAsync(report, deadline.Token).ConfigureAwait(false);
                    if (count == 0)
                        return null;
                    if (MatchesReply(report.AsSpan(0, count), request, bluetooth))
                        return report;
                    if (count >= 6 && report[0] == LongReport && (report[1] == device || (bluetooth && report[1] == 0))
                        && report[2] == 0xFF && report[3] == request[2] && report[4] == request[3])
                        return null;
                }
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                return null;
            }
        }
    }
}
