using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace PeripheralBatteryMonitor.Devices.Bluetooth;

internal static class WindowsBluetoothBattery
{
    private const uint PresentByEnumerator = 0x101;
    private const uint ByteProperty = 3;
    private const uint GuidProperty = 13;
    // 一部の HID マウスや HFP ヘッドセットなど、Bluetooth の PnP ノードが使う残量プロパティ。
    private static readonly PropertyKey Battery = new(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);
    private static readonly PropertyKey Container = new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);

    public static int? TryRead(Guid? containerId, string? address)
    {
        string? addressToken = BluetoothClassicConnections.TryParseAddress(address, out ulong bluetoothAddress)
            ? "DEV_" + bluetoothAddress.ToString("X12", CultureInfo.InvariantCulture) : null;

        if (!containerId.HasValue && addressToken is null)
            return null;

        var value = new byte[1];
        var identifier = new byte[16];
        foreach (string enumerator in new[] { "BTHLE", "BTHLEDEVICE", "BTHENUM" })
        {
            if (CM_Get_Device_ID_List_Size(out uint characters, enumerator, PresentByEnumerator) != 0 || characters <= 1)
                continue;

            var buffer = new char[characters];
            if (CM_Get_Device_ID_List(enumerator, buffer, characters, PresentByEnumerator) != 0)
                continue;

            foreach (string instance in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (CM_Locate_DevNode(out uint node, instance, 0) != 0 ||
                    !ReadProperty(node, in Battery, ByteProperty, value) || value[0] > 100)
                    continue;

                bool match = (containerId.HasValue && ReadProperty(node, in Container, GuidProperty, identifier)
                    && new Guid(identifier) == containerId.Value)
                    || (addressToken is not null && MatchesAddress(instance, addressToken));
                if (match)
                    return value[0];
            }
        }

        return null;
    }

    private static bool MatchesAddress(string instance, string token)
    {
        int index = instance.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        int end = index + token.Length;
        return index >= 0 && (end == instance.Length || !Uri.IsHexDigit(instance[end]));
    }

    private static bool ReadProperty(uint node, in PropertyKey key, uint expectedType, byte[] value)
    {
        uint size = (uint)value.Length;
        return CM_Get_DevNode_Property(node, in key, out uint type, value, ref size, 0) == 0
            && type == expectedType && size == value.Length;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(Guid formatId, uint propertyId)
    {
        public readonly Guid FormatId = formatId;
        public readonly uint PropertyId = propertyId;
    }

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_List_SizeW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_ID_List_Size(out uint size, string filter, uint flags);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_ListW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_ID_List(string filter,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2, SizeParamIndex = 2)] char[] buffer,
        uint size, uint flags);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Locate_DevNode(out uint node, string instance, uint flags);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW", ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_Property(uint node, in PropertyKey key, out uint type,
        [Out] byte[] buffer, ref uint size, uint flags);
}
