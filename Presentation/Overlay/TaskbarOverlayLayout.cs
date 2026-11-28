using System;
using System.Drawing;
using PeripheralBatteryMonitor.Configuration;

namespace PeripheralBatteryMonitor.Presentation.Overlay;

internal static class TaskbarOverlayLayout
{
    public static bool IsTrayAnchor(Rectangle taskbar, Rectangle candidate) =>
        candidate.Width >= 16 && candidate.Width <= taskbar.Width / 2
        && candidate.Height >= Math.Max(1, taskbar.Height / 3)
        && candidate.Right >= taskbar.Right - Math.Max(16, taskbar.Height);

    public static bool CoversMonitor(Rectangle monitor, Rectangle foreground, int windowStyle)
    {
        const int caption = 0x00C00000;
        const int resizableFrame = 0x00040000;
        const int tolerance = 2;
        bool hasFrame = (windowStyle & caption) == caption || (windowStyle & resizableFrame) != 0;
        return !hasFrame
            && foreground.Left <= monitor.Left + tolerance && foreground.Top <= monitor.Top + tolerance
            && foreground.Right >= monitor.Right - tolerance && foreground.Bottom >= monitor.Bottom - tolerance;
    }

    public static (Rectangle Bounds, bool OnTaskbar) Place(Rectangle monitor, Rectangle workArea,
        Rectangle taskbar, Rectangle tray, Size panel, int gap, int revealInset, OverlayPosition position = OverlayPosition.Taskbar)
    {
        if (position is OverlayPosition.TopRight or OverlayPosition.BottomRight or OverlayPosition.TopLeft or OverlayPosition.BottomLeft)
        {
            bool left = position is OverlayPosition.TopLeft or OverlayPosition.BottomLeft;
            bool top = position is OverlayPosition.TopLeft or OverlayPosition.TopRight;
            int cornerX = CornerCoordinate(workArea.Left, workArea.Right, panel.Width, gap, left);
            int cornerY = CornerCoordinate(workArea.Top, workArea.Bottom, panel.Height, gap, top);
            return (new Rectangle(cornerX, cornerY, panel.Width, panel.Height), false);
        }

        Rectangle visibleBar = Rectangle.Intersect(taskbar, monitor);
        Rectangle visibleTray = Rectangle.Intersect(tray, visibleBar);
        int barX = visibleTray.Left - panel.Width - gap;
        if (visibleBar.Width > visibleBar.Height && visibleBar.Height >= panel.Height + 2
            && visibleTray.Width > 0 && visibleTray.Height > 0 && barX >= visibleBar.Left + gap)
        {
            int barY = visibleBar.Top + (visibleBar.Height - panel.Height) / 2;
            return (new Rectangle(barX, barY, panel.Width, panel.Height), true);
        }

        int x = Math.Max(workArea.Left, workArea.Right - panel.Width - gap);
        bool topTaskbar = taskbar.Height > 0 && taskbar.Width > taskbar.Height
            && (long)taskbar.Top + taskbar.Bottom < (long)monitor.Top + monitor.Bottom;
        if (topTaskbar)
        {
            int top = workArea.Top;
            if (visibleBar.Top == monitor.Top && visibleBar.Height >= panel.Height)
                top = Math.Max(top, visibleBar.Bottom);
            else if (top - monitor.Top < gap)
                top += revealInset;

            int belowTaskbar = Math.Max(workArea.Top, Math.Min(top + gap, workArea.Bottom - panel.Height));
            return (new Rectangle(x, belowTaskbar, panel.Width, panel.Height), false);
        }

        int bottom = workArea.Bottom;
        if (visibleBar.Width > visibleBar.Height && visibleBar.Bottom == monitor.Bottom && visibleBar.Height >= panel.Height)
            bottom = Math.Min(bottom, visibleBar.Top);
        else if (monitor.Bottom - bottom < gap)
            bottom -= revealInset;

        int y = Math.Max(workArea.Top, bottom - panel.Height - gap);
        return (new Rectangle(x, y, panel.Width, panel.Height), false);
    }

    private static int CornerCoordinate(int start, int end, int panelSize, int gap, bool alignStart)
    {
        int last = Math.Max(start, end - panelSize);
        return alignStart ? Math.Min(start + gap, last) : Math.Max(start, last - gap);
    }
}
