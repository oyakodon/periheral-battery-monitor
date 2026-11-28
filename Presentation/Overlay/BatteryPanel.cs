using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media.Imaging;
using PeripheralBatteryMonitor.Configuration;
using PeripheralBatteryMonitor.Monitoring;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace PeripheralBatteryMonitor.Presentation.Overlay;

internal sealed class BatteryPanel : IDisposable
{
    private LayeredOverlay? overlay;
    private (DeviceKind Kind, string Value, bool Waiting)[] last = [];
    private BitmapSource? frame;
    private BitmapSource? displayedFrame;
    private Drawing.Rectangle displayedBounds;
    private uint frameDpi;
    private (IntPtr Foreground, IntPtr Taskbar) zOrderContext;
    private bool triedTaskbarRaise;
    private IntPtr lastTrayTaskbar;
    private readonly TaskbarAnchor trayAnchor = new();

    public event Action<Drawing.Point>? ContextMenuRequested;
    public event Action? OpenRequested;
    public IntPtr TaskbarHandle { get; private set; }
    public string Status { get; private set; } = "";

    public void Update(IReadOnlyList<DeviceStatus> statuses, AppSettings settings)
    {
        var now = DateTimeOffset.Now;
        var items = statuses.Where(status => status.HasBattery(now)).Take(3)
            .Select(status => (Kind: status.Device.Kind, Value: status.Display(now), Waiting: status.Current.State == BatteryState.NoResponse)).ToArray();
        if (!settings.ShowPanel)
        {
            TaskbarHandle = IntPtr.Zero;
            Hide("タスクバーのオーバーレイはオフです。");
            return;
        }
        if (items.Length == 0)
            items = [(DeviceKind.Other, "残量", false)];

        bool followsTaskbar = settings.Position == OverlayPosition.Taskbar;
        if (!followsTaskbar && lastTrayTaskbar != IntPtr.Zero)
        {
            lastTrayTaskbar = IntPtr.Zero;
            trayAnchor.Reset();
        }

        var screen = OverlayDisplays.Resolve(settings.MonitorDeviceName);
        if (screen is null || !TryGetTaskbar(screen, followsTaskbar, out var monitor, out var work, out var taskbar, out var tray,
            out bool autoHide, out uint dpi, out var taskbarHandle))
        {
            TaskbarHandle = IntPtr.Zero;
            Hide("モニターの位置を確認できませんでした。");
            return;
        }

        TaskbarHandle = followsTaskbar ? taskbarHandle : IntPtr.Zero;
        IntPtr foreground = GetForegroundWindow();
        if (SHQueryUserNotificationState(out var state) == 0
            && ((state is NotificationState.NotPresent or NotificationState.Presentation)
                || (state == NotificationState.FullScreenDirect3D && ForegroundIsOnMonitor(foreground, monitor))))
        {
            Hide("Windows の全画面・プレゼンテーション状態に合わせてオーバーレイを隠しています。");
            return;
        }
        if (ForegroundCoversMonitor(monitor, foreground, taskbarHandle))
        {
            Hide("全画面表示中はオーバーレイを隠しています。");
            return;
        }

        if (frame is null || frameDpi != dpi || !items.SequenceEqual(last))
        {
            frame = OverlayRenderer.Render(items, dpi);
            last = items;
            frameDpi = dpi;
        }

        var size = new Drawing.Size(frame.PixelWidth, frame.PixelHeight);
        double scale = dpi / 96.0;
        int gap = Math.Max(4, (int)Math.Round(6 * scale));
        int revealInset = autoHide ? (int)Math.Round(48 * scale) : 0;
        var placement = TaskbarOverlayLayout.Place(monitor, work, taskbar, tray, size, gap, revealInset, settings.Position);
        if (overlay is null)
        {
            overlay = new LayeredOverlay();
            overlay.ContextMenuRequested += point => ContextMenuRequested?.Invoke(point);
            overlay.OpenRequested += () => OpenRequested?.Invoke();
        }
        bool showing = !overlay.Visible;
        if (showing || frame != displayedFrame || placement.Bounds != displayedBounds)
        {
            // 1 回の Windows API 呼び出しで描画内容、サイズ、位置を同時に反映する。
            if (!overlay.Present(frame, placement.Bounds))
            {
                Hide("タスクバーのオーバーレイを描画できませんでした。");
                return;
            }

            displayedFrame = frame;
            displayedBounds = placement.Bounds;
        }

        if (showing && !overlay.ShowOnTop())
        {
            Hide("タスクバーのオーバーレイを表示できませんでした。");
            return;
        }

        var context = (foreground, taskbarHandle);
        if (showing || context != zOrderContext)
        {
            zOrderContext = context;
            triedTaskbarRaise = false;
        }
        if (placement.OnTaskbar && overlay.IsBehind(taskbarHandle))
        {
            // 前面のアプリが切り替わると、Explorer がタスクバーを手前に出すことがある。
            if (!triedTaskbarRaise)
            {
                triedTaskbarRaise = true;
                overlay.RaiseWithoutShowing();
            }
            if (overlay.IsBehind(taskbarHandle))
            {
                Status = "タスクバーがオーバーレイの手前に表示されています。";
                return;
            }
        }

        string positionLabel = followsTaskbar
            ? (placement.OnTaskbar ? "タスクバー上" : "タスクバーの近く")
            : OverlayPositionChoice.All.First(choice => choice.Position == settings.Position).Label;
        Status = $"オーバーレイ表示先：{positionLabel}";
    }

    private void Hide(string reason)
    {
        Status = reason;
        overlay?.Hide();
    }

    public void ActivateForMenu() => overlay?.ActivateForMenu();
    public void RestoreFocusAfterMenu() => overlay?.RestoreFocusAfterMenu();

    public void Dispose() => overlay?.Dispose();

    private static bool ForegroundIsOnMonitor(IntPtr foreground, Drawing.Rectangle monitor)
    {
        return GetWindowRect(foreground, out var bounds) && monitor.IntersectsWith(bounds.ToRectangle());
    }

    private static bool ForegroundCoversMonitor(Drawing.Rectangle monitor, IntPtr foreground, IntPtr taskbarHandle)
    {
        if (foreground == IntPtr.Zero || foreground == GetShellWindow() || !IsWindowVisible(foreground))
            return false;

        var className = new StringBuilder(64);
        GetClassName(foreground, className, className.Capacity);
        string windowClass = className.ToString();
        if (windowClass is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            return false;

        // デスクトップやタスクバーのポップアップにフォーカスが移ると、Explorer がモニター全体と同じ大きさのウィンドウを使うことがある。
        if (taskbarHandle != IntPtr.Zero && windowClass is not ("CabinetWClass" or "ExploreWClass"))
        {
            GetWindowThreadProcessId(taskbarHandle, out uint shellProcess);
            GetWindowThreadProcessId(foreground, out uint foregroundProcess);
            if (shellProcess != 0 && foregroundProcess == shellProcess)
                return false;
        }

        const int extendedFrameBounds = 9;
        if (DwmGetWindowAttribute(foreground, extendedFrameBounds, out var frame, Marshal.SizeOf<RectPixels>()) != 0
            && !GetWindowRect(foreground, out frame))
            return false;

        const int windowStyle = -16;
        return frame.HasArea && TaskbarOverlayLayout.CoversMonitor(monitor, frame.ToRectangle(),
            GetWindowLong(foreground, windowStyle));
    }

    private bool TryGetTaskbar(Forms.Screen screen, bool followsTaskbar, out Drawing.Rectangle monitor, out Drawing.Rectangle work,
        out Drawing.Rectangle taskbar, out Drawing.Rectangle tray, out bool autoHide, out uint dpi, out IntPtr taskbarHandle)
    {
        monitor = screen.Bounds;
        work = screen.WorkingArea;
        taskbar = tray = Drawing.Rectangle.Empty;
        dpi = 96;
        autoHide = false;

        const uint defaultToNearest = 2;
        var center = new PointPixels { X = monitor.Left + monitor.Width / 2, Y = monitor.Top + monitor.Height / 2 };
        IntPtr screenHandle = MonitorFromPoint(center, defaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (GetMonitorInfo(screenHandle, ref info))
        {
            monitor = info.Bounds.ToRectangle();
            work = info.Work.ToRectangle();
        }
        taskbarHandle = FindTaskbar(screenHandle);
        if (monitor.Width <= 0 || monitor.Height <= 0)
            return false;

        if (taskbarHandle != IntPtr.Zero && GetWindowRect(taskbarHandle, out var bar) && bar.HasArea)
        {
            taskbar = bar.ToRectangle();
            uint taskbarDpi = GetDpiForWindow(taskbarHandle);
            if (taskbarDpi != 0)
                dpi = taskbarDpi;
            if (followsTaskbar)
            {
                autoHide = IsAutoHidden(monitor, taskbar, screen.Primary);
                tray = GetTrayBounds(taskbarHandle, taskbar);
            }
        }
        else if (GetDpiForMonitor(screenHandle, 0, out uint monitorDpi, out _) == 0 && monitorDpi != 0)
        {
            dpi = monitorDpi;
        }
        return true;
    }

    private static IntPtr FindTaskbar(IntPtr monitor)
    {
        const uint defaultToNearest = 2;
        IntPtr primary = FindWindow("Shell_TrayWnd", null);
        if (primary != IntPtr.Zero && MonitorFromWindow(primary, defaultToNearest) == monitor)
            return primary;

        IntPtr secondary = IntPtr.Zero;
        while ((secondary = FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
        {
            if (MonitorFromWindow(secondary, defaultToNearest) == monitor)
                return secondary;
        }
        return IntPtr.Zero;
    }

    private Drawing.Rectangle GetTrayBounds(IntPtr taskbarHandle, Drawing.Rectangle taskbar)
    {
        if (lastTrayTaskbar != taskbarHandle)
        {
            lastTrayTaskbar = taskbarHandle;
            trayAnchor.Reset();
        }

        IntPtr trayHandle = FindWindowEx(taskbarHandle, IntPtr.Zero, "TrayNotifyWnd", null);
        if (trayHandle == IntPtr.Zero)
            trayHandle = FindWindowEx(taskbarHandle, IntPtr.Zero, "ClockButton", null);

        // フォーカスの切り替え時に、通知領域の位置をシェルから一時的に取得できなくなることがある。
        if (trayHandle != IntPtr.Zero && GetWindowRect(trayHandle, out var bounds) && bounds.HasArea)
        {
            var candidate = Drawing.Rectangle.Intersect(taskbar, bounds.ToRectangle());
            if (TaskbarOverlayLayout.IsTrayAnchor(taskbar, candidate))
                return trayAnchor.Update(candidate);
        }

        // Windows 11 のセカンダリタスクバーでは、時計が別の合成用ウィンドウに表示されることがある。
        IntPtr bridge = IntPtr.Zero;
        const string bridgeClass = "Windows.UI.Composition.DesktopWindowContentBridge";
        while ((bridge = FindWindowEx(taskbarHandle, bridge, bridgeClass, null)) != IntPtr.Zero)
        {
            if (!GetWindowRect(bridge, out var bridgeBounds) || !bridgeBounds.HasArea)
                continue;

            var candidate = Drawing.Rectangle.Intersect(taskbar, bridgeBounds.ToRectangle());
            if (TaskbarOverlayLayout.IsTrayAnchor(taskbar, candidate))
                return trayAnchor.Update(candidate);
        }
        return trayAnchor.Update(Drawing.Rectangle.Empty);
    }

    private static bool IsAutoHidden(Drawing.Rectangle monitor, Drawing.Rectangle taskbar, bool primary)
    {
        var barBounds = new RectPixels { Left = monitor.Left, Top = monitor.Top, Right = monitor.Right, Bottom = monitor.Bottom };
        uint edge;
        if (taskbar.Width >= taskbar.Height)
            edge = (long)taskbar.Top + taskbar.Bottom < (long)monitor.Top + monitor.Bottom ? 1u : 3u;
        else
            edge = (long)taskbar.Left + taskbar.Right < (long)monitor.Left + monitor.Right ? 0u : 2u;
        var appBar = new AppBar { Size = (uint)Marshal.SizeOf<AppBar>(), Bounds = barBounds, Edge = edge };
        const uint getAutoHideForMonitor = 11;
        if (SHAppBarMessage(getAutoHideForMonitor, ref appBar) != UIntPtr.Zero)
            return true;

        const uint getTaskbarState = 4;
        const uint autoHideFlag = 1;
        return primary && (SHAppBarMessage(getTaskbarState, ref appBar).ToUInt64() & autoHideFlag) != 0;
    }

    private enum NotificationState { NotPresent = 1, FullScreenDirect3D = 3, Presentation = 4 }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointPixels { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectPixels
    {
        public int Left, Top, Right, Bottom;
        public readonly bool HasArea => Right > Left && Bottom > Top;
        public readonly Drawing.Rectangle ToRectangle() => Drawing.Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public RectPixels Bounds, Work; public int Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBar
    {
        public uint Size;
        public IntPtr Window;
        public uint Callback, Edge;
        public RectPixels Bounds;
        public IntPtr Parameter;
    }

    [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr FindWindow(string className, string? title);
    [DllImport("user32.dll", EntryPoint = "FindWindowExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? title);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int maxCount);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true)]
    private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out RectPixels value, int size);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(PointPixels point, uint flags);
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint x, out uint y);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out RectPixels bounds);
    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint message, ref AppBar data);
    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out NotificationState state);
}
