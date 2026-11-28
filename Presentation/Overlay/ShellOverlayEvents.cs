using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace PeripheralBatteryMonitor.Presentation.Overlay;

internal sealed class ShellOverlayEvents : IDisposable
{
    private const uint ForegroundChanged = 0x0003;
    private const uint ObjectReordered = 0x8004;
    private const uint SkipOwnProcess = 0x0002;

    private readonly Dispatcher dispatcher;
    private readonly Action update;
    private readonly WinEventCallback callback;
    private readonly IntPtr foregroundHook;
    private IntPtr taskbar;
    private IntPtr reorderHook;
    private bool scheduled;
    private bool disposed;

    public ShellOverlayEvents(Dispatcher dispatcher, Action update)
    {
        this.dispatcher = dispatcher;
        this.update = update;
        callback = OnWinEvent;
        foregroundHook = SetWinEventHook(ForegroundChanged, ForegroundChanged, IntPtr.Zero, callback, 0, 0, SkipOwnProcess);
    }

    public void WatchTaskbar(IntPtr window)
    {
        if (window == taskbar)
            return;

        if (reorderHook != IntPtr.Zero)
            UnhookWinEvent(reorderHook);

        taskbar = window;
        reorderHook = IntPtr.Zero;
        if (window != IntPtr.Zero)
        {
            uint thread = GetWindowThreadProcessId(window, out uint process);
            if (thread != 0)
                reorderHook = SetWinEventHook(ObjectReordered, ObjectReordered, IntPtr.Zero, callback, process, thread, SkipOwnProcess);
        }
    }

    private void OnWinEvent(IntPtr hook, uint kind, IntPtr window, int objectId, int childId, uint thread, uint time)
    {
        if (disposed || scheduled || (kind == ObjectReordered && (objectId != 0 || childId != 0)))
            return;

        scheduled = true;
        dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
        {
            scheduled = false;
            if (!disposed)
                update();
        });
    }

    public void Dispose()
    {
        disposed = true;
        if (reorderHook != IntPtr.Zero)
            UnhookWinEvent(reorderHook);
        if (foregroundHook != IntPtr.Zero)
            UnhookWinEvent(foregroundHook);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void WinEventCallback(IntPtr hook, uint kind, IntPtr window, int objectId, int childId, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventCallback callback,
        uint process, uint thread, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
}
