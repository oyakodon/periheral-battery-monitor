using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PeripheralBatteryMonitor.Devices.Hid;

internal static class WindowsHid
{
    public static SafeFileHandle OpenReadWrite(string path)
    {
        const uint readWriteAccess = 0xC0000000;
        const uint shareReadWrite = 3;
        const uint openExisting = 3;
        const uint overlapped = 0x40000000;
        return CreateFile(path, readWriteAccess, shareReadWrite, IntPtr.Zero, openExisting, overlapped, IntPtr.Zero);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr securityAttributes,
        uint disposition, uint flags, IntPtr templateFile);
}
