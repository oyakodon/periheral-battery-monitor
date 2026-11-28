using System.Collections.Generic;
using PeripheralBatteryMonitor.Configuration;

namespace PeripheralBatteryMonitor.Presentation.Overlay;

internal sealed record OverlayPositionChoice(OverlayPosition Position, string Label)
{
    public static IReadOnlyList<OverlayPositionChoice> All { get; } =
    [
        new(OverlayPosition.Taskbar, "タスクバー準拠"),
        new(OverlayPosition.TopRight, "右上"),
        new(OverlayPosition.BottomRight, "右下"),
        new(OverlayPosition.TopLeft, "左上"),
        new(OverlayPosition.BottomLeft, "左下")
    ];
}
