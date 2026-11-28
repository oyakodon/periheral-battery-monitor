using System;
using System.Collections.Generic;
using System.Windows.Threading;
using PeripheralBatteryMonitor.Devices.Bluetooth;
using PeripheralBatteryMonitor.Devices.Gamepads;
using PeripheralBatteryMonitor.Devices.Hid;
using PeripheralBatteryMonitor.Monitoring;

namespace PeripheralBatteryMonitor.Devices;

internal sealed class WindowsDevices : IDisposable
{
    private readonly DeviceWatchers watchers;
    private readonly GamepadSource gamepads;
    private readonly IBatteryDeviceSource[] sources;

    public WindowsDevices(Dispatcher dispatcher)
    {
        watchers = new DeviceWatchers(dispatcher);
        var mouse = new ErgoM575Source(watchers);
        var bluetooth = new BluetoothBatterySource(watchers, mouse.MatchBluetooth);
        gamepads = new GamepadSource(watchers);
        // Bluetooth と HID の情報を統合した機器を、HID 単独の機器より優先する。
        sources = [bluetooth, mouse, new InzoneBudsSource(watchers), gamepads];
    }

    public bool Ready => watchers.Ready;
    public bool DiscoveryFailed => watchers.DiscoveryFailed;
    public event Action? Changed
    {
        add => watchers.Changed += value;
        remove => watchers.Changed -= value;
    }

    public IReadOnlyDictionary<string, Device> Snapshot()
    {
        var devices = new Dictionary<string, Device>();
        foreach (var source in sources)
            source.Collect(devices);
        return devices;
    }

    public void Dispose()
    {
        gamepads.Dispose();
        watchers.Dispose();
    }
}
