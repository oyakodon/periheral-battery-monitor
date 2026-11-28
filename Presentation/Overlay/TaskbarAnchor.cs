using System;
using System.Drawing;

namespace PeripheralBatteryMonitor.Presentation.Overlay;

internal sealed class TaskbarAnchor(TimeProvider? timeProvider = null)
{
    private static readonly TimeSpan MinimumStableTime = TimeSpan.FromMilliseconds(150);
    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;
    private Rectangle current;
    private Rectangle pending;
    private long pendingSince;

    public Rectangle Update(Rectangle candidate)
    {
        if (candidate.IsEmpty || candidate == current)
        {
            pending = Rectangle.Empty;
            return current;
        }

        if (current.IsEmpty || (candidate == pending && time.GetElapsedTime(pendingSince) >= MinimumStableTime))
        {
            current = candidate;
            pending = Rectangle.Empty;
        }
        else if (candidate != pending)
        {
            pending = candidate;
            pendingSince = time.GetTimestamp();
        }
        return current;
    }

    public void Reset()
    {
        current = Rectangle.Empty;
        pending = Rectangle.Empty;
    }
}
