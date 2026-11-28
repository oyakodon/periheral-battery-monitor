using System;
using System.Collections.Generic;
using System.Linq;
using Forms = System.Windows.Forms;

namespace PeripheralBatteryMonitor.Presentation.Overlay;

internal sealed record OverlayDisplay(string? DeviceName, string Label);

internal static class OverlayDisplays
{
    public static IReadOnlyList<OverlayDisplay> Choices()
    {
        var choices = new List<OverlayDisplay> { new(null, "メインディスプレイに従う") };
        foreach (var screen in Forms.Screen.AllScreens.OrderBy(screen => screen.DeviceName, StringComparer.OrdinalIgnoreCase))
        {
            string id = screen.DeviceName;
            string number = id.StartsWith(@"\\.\DISPLAY", StringComparison.OrdinalIgnoreCase) ? id[11..] : id;
            string primary = screen.Primary ? "・メイン" : "";
            choices.Add(new OverlayDisplay(id, $"ディスプレイ {number}（{screen.Bounds.Width} × {screen.Bounds.Height}{primary}）"));
        }
        return choices;
    }

    public static Forms.Screen? Resolve(string? preferred)
    {
        var screens = Forms.Screen.AllScreens;
        return screens.FirstOrDefault(screen => string.Equals(screen.DeviceName, preferred, StringComparison.OrdinalIgnoreCase))
            ?? screens.FirstOrDefault(screen => screen.Primary) ?? screens.FirstOrDefault();
    }
}
