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

internal static class InzoneBuds
{
    private const int ReportSize = 64;
    private const byte ReportId = 0x02;
    private const byte BatteryEvent = 0x04;

    public static string Selector => HidDevice.GetDeviceSelector(0xFF04, 0x01, 0x054C, 0x0EC2);

    public static async Task<Reading> ReadAsync(string path)
    {
        using var handle = WindowsHid.OpenReadWrite(path);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            if (error is 2 or 1167)
                return Reading.Disconnected;
            if (error == 5)
                return new Reading(BatteryState.Denied);

            throw new Win32Exception(error);
        }

        using var stream = new FileStream(handle, FileAccess.ReadWrite, bufferSize: 1, isAsync: true);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var response = new byte[ReportSize];
        ushort transaction = (ushort)RandomNumberGenerator.GetInt32(1, 0x10000);
        try
        {
            await stream.WriteAsync(CreateRequest(transaction), timeout.Token).ConfigureAwait(false);
            while (true)
            {
                int count = await stream.ReadAsync(response, timeout.Token).ConfigureAwait(false);
                if (count == 0)
                    return Reading.Disconnected;

                if (ParseResponse(response.AsSpan(0, count), transaction) is { } reading)
                    return reading;
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            // 両方のイヤホンをケースに収納しても、USB レシーバーは Windows に認識され続けることがある。
            return Reading.TimedOut;
        }
    }

    // 実測に基づく Sony のレポート形式は openinzone のプロトコル資料を参照。
    // https://github.com/penguinwokrs/openinzone/blob/main/docs/PROTOCOL.md
    internal static byte[] CreateRequest(ushort transaction)
    {
        var report = new byte[ReportSize];
        report[0] = ReportId;
        report[1] = 12;
        Span<byte> packet = report.AsSpan(2, 12);
        packet[0] = 0x01;
        packet[2] = 0xFC;
        packet[3] = 8;
        packet[4] = 0x96;
        packet[5] = 0xC3;
        packet[6] = 0x41; // PC からイヤホンへの送信
        packet[7] = BatteryEvent;
        packet[8] = 0x01; // GET（取得要求）
        BinaryPrimitives.WriteUInt16LittleEndian(packet[9..], transaction);
        packet[^1] = Checksum(packet[4..^1]);
        return report;
    }

    internal static Reading? ParseResponse(ReadOnlySpan<byte> report, ushort transaction)
    {
        const int packetSize = 18;
        if (report.Length < packetSize + 2 || report[0] != ReportId || report[1] != packetSize)
            return null;

        var packet = report.Slice(2, packetSize);
        if (packet[0] != 0x04 || packet[1] != 0xFF || packet[2] != 15
            || packet[4] != 0x96 || packet[5] != 0xC3 || packet[6] != 0x14
            || packet[7] != BatteryEvent || packet[8] != 0x10
            || BinaryPrimitives.ReadUInt16LittleEndian(packet[9..]) != transaction
            || packet[^1] != Checksum(packet[3..^1]))
            return null;

        int? left = Percent(packet[12]);
        int? right = Percent(packet[14]);
        int? chargingCase = Percent(packet[16]);
        int? lowest = left.HasValue && right.HasValue ? Math.Min(left.Value, right.Value) : left ?? right;
        return lowest is int percent
            ? Reading.Percent(percent, $"左 {Format(left)}  ·  右 {Format(right)}  ·  ケース {Format(chargingCase)}")
            : Reading.Disconnected;
    }

    private static int? Percent(byte value) => value <= 100 ? value : null;
    private static string Format(int? percent) => percent is int value ? $"{value}%" : "—";

    private static byte Checksum(ReadOnlySpan<byte> bytes)
    {
        int sum = 0;
        foreach (byte value in bytes)
            sum += value;
        return (byte)(sum & 0xFF);
    }
}
