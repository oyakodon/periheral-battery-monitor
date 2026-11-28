using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

namespace PeripheralBatteryMonitor.Devices.Bluetooth;

internal static class BluetoothClassicConnections
{
    public static HashSet<ulong>? ReadConnectedAddresses()
    {
        var addresses = new HashSet<ulong>();
        var search = new SearchParams { Size = (uint)Marshal.SizeOf<SearchParams>(), ReturnConnected = 1 };
        var device = new DeviceInfo { Size = (uint)Marshal.SizeOf<DeviceInfo>() };
        IntPtr searchHandle = BluetoothFindFirstDevice(ref search, ref device);
        const int noMoreItems = 259;
        if (searchHandle == IntPtr.Zero)
            return Marshal.GetLastWin32Error() == noMoreItems ? addresses : null;

        try
        {
            do
            {
                if (device.Connected != 0)
                    addresses.Add(device.Address);
                device.Size = (uint)Marshal.SizeOf<DeviceInfo>();
            } while (BluetoothFindNextDevice(searchHandle, ref device));

            return Marshal.GetLastWin32Error() == noMoreItems ? addresses : null;
        }
        finally
        {
            BluetoothFindDeviceClose(searchHandle);
        }
    }

    public static bool TryParseAddress(string? text, out ulong address)
    {
        string? digits = text?.Replace(":", "").Replace("-", "");
        address = 0;
        return digits?.Length == 12 && ulong.TryParse(digits, NumberStyles.AllowHexSpecifier,
            CultureInfo.InvariantCulture, out address) && address != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SearchParams
    {
        public uint Size;
        public int ReturnAuthenticated, ReturnRemembered, ReturnUnknown, ReturnConnected, IssueInquiry;
        public byte InquiryTimeoutMultiplier;
        public IntPtr Radio;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DeviceInfo
    {
        public uint Size;
        public ulong Address;
        public uint ClassOfDevice;
        public int Connected, Remembered, Authenticated;
        public SystemTime LastSeen, LastUsed;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
        public string Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [DllImport("bthprops.cpl", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstDevice(ref SearchParams search, ref DeviceInfo device);

    [DllImport("bthprops.cpl", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindNextDevice(IntPtr search, ref DeviceInfo device);

    [DllImport("bthprops.cpl", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindDeviceClose(IntPtr search);
}
