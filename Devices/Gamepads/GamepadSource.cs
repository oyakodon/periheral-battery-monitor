using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using PeripheralBatteryMonitor.Monitoring;
using Windows.Gaming.Input;

namespace PeripheralBatteryMonitor.Devices.Gamepads;

internal sealed class GamepadSource : IBatteryDeviceSource, IDisposable
{
    private readonly DeviceWatchers watchers;
    private readonly Dictionary<uint, string> xinputIds = [];

    public GamepadSource(DeviceWatchers watchers)
    {
        this.watchers = watchers;
        RawGameController.RawGameControllerAdded += ControllerChanged;
        RawGameController.RawGameControllerRemoved += ControllerChanged;
    }

    private void ControllerChanged(object? sender, RawGameController controller) => watchers.Post(xinputIds.Clear);

    public void Collect(Dictionary<string, Device> devices)
    {
        var xinput = new List<Device>();
        for (uint slot = 0; slot < 4; slot++)
        {
            uint result = XInputGetBatteryInformation(slot, 0, out var battery);
            if (result != 0 || battery.Type == 0)
            {
                xinputIds.Remove(slot);
                continue;
            }

            if (!xinputIds.TryGetValue(slot, out string? id))
            {
                id = "xinput:" + Guid.NewGuid().ToString("N");
                xinputIds[slot] = id;
            }

            var reading = ReadXInput(battery);
            xinput.Add(new Device(id, $"XInput コントローラー {slot + 1}", "XInput", DeviceKind.Gamepad,
                () => Task.FromResult(reading), reading));
        }

        var raw = new List<Device>();
        foreach (var controller in RawGameController.RawGameControllers)
        {
            string id = "gamepad:" + controller.NonRoamableId;
            string name = string.IsNullOrWhiteSpace(controller.DisplayName) ? "ゲームパッド" : controller.DisplayName;
            var reading = ReadGamepad(controller);
            raw.Add(new Device(id, name, "Windows.Gaming.Input", DeviceKind.Gamepad,
                () => Task.FromResult(reading), reading));
        }

        var rawWithBattery = raw.Where(device => device.ReportedValue is Reading { State: BatteryState.Level }).ToArray();
        var xinputWithBattery = xinput.Where(device => device.ReportedValue is Reading { State: BatteryState.Level }).ToArray();
        // 両 API に共通する安定した識別子がないため、残量を取得できた台数が同じか多ければ Windows.Gaming.Input を優先する。
        var gamepads = xinputWithBattery.Length > rawWithBattery.Length ? xinput : raw.Count > 0 ? raw : xinput;
        foreach (var device in gamepads)
            devices[device.Id] = device;
    }

    private static Reading ReadGamepad(RawGameController controller)
    {
        try
        {
            var report = controller.TryGetBatteryReport();
            if (report?.RemainingCapacityInMilliwattHours is int remaining &&
                report.FullChargeCapacityInMilliwattHours is int full && full > 0 && remaining >= 0 && remaining <= full)
            {
                int percent = (int)Math.Round(100d * remaining / full, MidpointRounding.AwayFromZero);
                return Reading.Percent(percent);
            }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
        {
            // 機器の一覧を取得している途中で、コントローラーが切断されることがある。
            Debug.WriteLine(ex);
        }

        return new Reading(BatteryState.Unsupported, Detail: "コントローラーが容量情報を公開していません。");
    }

    private static Reading ReadXInput(XInputBattery battery) => battery switch
    {
        { Type: 1 } => new Reading(BatteryState.Wired),
        { Type: 2 or 3, Level: <= 3 } => new Reading(BatteryState.Level, battery.Level switch
        {
            0 => "空",
            1 => "低",
            2 => "中",
            _ => "満"
        }),
        _ => new Reading(BatteryState.Unsupported)
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputBattery
    {
        public byte Type;
        public byte Level;
    }

    [DllImport("xinput1_4.dll", ExactSpelling = true)]
    private static extern uint XInputGetBatteryInformation(uint userIndex, byte deviceType, out XInputBattery battery);

    public void Dispose()
    {
        RawGameController.RawGameControllerAdded -= ControllerChanged;
        RawGameController.RawGameControllerRemoved -= ControllerChanged;
    }
}
