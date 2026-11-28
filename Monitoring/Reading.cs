namespace PeripheralBatteryMonitor.Monitoring;

internal enum BatteryState { NotRead, Level, NoResponse, Disconnected, Wired, Unsupported, Denied, Failed }

internal sealed record Reading(BatteryState State, string? Value = null, string? Detail = null)
{
    public static Reading Percent(int percent, string? detail = null) => new(BatteryState.Level, $"{percent}%", detail);
    public static Reading NoResponse { get; } = new(BatteryState.NoResponse);
    public static Reading Disconnected { get; } = new(BatteryState.Disconnected);
    public static Reading TimedOut { get; } = new(BatteryState.Failed, Detail: "機器からの応答がタイムアウトしました。");
}
