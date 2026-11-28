using System;

namespace PeripheralBatteryMonitor.Monitoring;

internal sealed class DeviceStatus(Device device)
{
    public Device Device { get; set; } = device;
    public Reading Current { get; private set; } = new(BatteryState.NotRead);
    public string? LastValue { get; private set; }
    public DateTimeOffset? LastReadAt { get; private set; }
    public bool IsVisible(DateTimeOffset now) => !Device.RequiresReading || Current.State == BatteryState.Level
        || (Current.State == BatteryState.NoResponse && HasBattery(now));

    public bool HasBattery(DateTimeOffset now) => Current.State == BatteryState.Level
        || (LastReadAt is { } last && (Current.State switch
        {
            BatteryState.Failed => now - last < TimeSpan.FromMinutes(3),
            BatteryState.NoResponse => Device.KeepLastReadingWithoutResponse is { } duration && now - last < duration,
            _ => false
        }));

    public void Apply(Reading reading, DateTimeOffset now)
    {
        Current = reading;
        if (reading.State == BatteryState.Level)
        {
            LastValue = reading.Value;
            LastReadAt = now;
        }
        else if (reading.State == BatteryState.Disconnected)
        {
            LastValue = null;
            LastReadAt = null;
        }
    }

    public string Display(DateTimeOffset now) => Current.State switch
    {
        BatteryState.Level => Current.Value ?? "—",
        BatteryState.NoResponse when HasBattery(now) => LastValue ?? "—",
        BatteryState.Failed when HasBattery(now) => $"{LastValue} · 更新待ち",
        BatteryState.Disconnected => "未接続",
        BatteryState.Wired => "有線",
        _ => "—"
    };

    public string Explanation => Current.Detail ?? Current.State switch
    {
        BatteryState.NotRead => "残量を取得中",
        BatteryState.NoResponse => "残量の応答待ち。省電力中などは最終取得値を表示します",
        BatteryState.Disconnected => "機器が接続されていません",
        BatteryState.Wired => "有線接続中",
        BatteryState.Unsupported => "この接続方式では残量を取得できません",
        BatteryState.Denied => "Windows が機器へのアクセスを拒否しました",
        BatteryState.Failed => "残量を取得できませんでした",
        _ => ""
    };
}
