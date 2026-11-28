using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using PeripheralBatteryMonitor.Configuration;
using PeripheralBatteryMonitor.Devices;
using PeripheralBatteryMonitor.Monitoring;
using PeripheralBatteryMonitor.Presentation;
using PeripheralBatteryMonitor.Presentation.Overlay;
using Forms = System.Windows.Forms;

namespace PeripheralBatteryMonitor;

internal sealed class App : Application
{
    private readonly BatteryMonitor monitor = new();
    private readonly BatteryPanel panel = new();
    private readonly MonitorWindow window = new();
    private readonly DispatcherTimer overlayTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private AppSettings settings = AppSettings.Load();
    private WindowsDevices? sources;
    private Forms.ContextMenuStrip? menu;
    private Forms.ToolStripMenuItem? moveMenu;
    private readonly Dictionary<OverlayPosition, Forms.ToolStripMenuItem> positionMenuItems = [];
    private ShellOverlayEvents? shellEvents;
    private bool consoleHandlerRegistered;

    [STAThread]
    public static void Main()
    {
        const string instanceName = @"Local\PeripheralBatteryMonitor";
        using var reopen = new EventWaitHandle(false, EventResetMode.AutoReset, instanceName + ".OpenWindow");
        using var instance = new Mutex(initiallyOwned: true, instanceName, out bool first);
        if (!first)
        {
            reopen.Set();
            return;
        }

        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var registration = ThreadPool.RegisterWaitForSingleObject(reopen, (_, _) =>
            app.Dispatcher.BeginInvoke(() => app.OpenWindow(settingsPage: false)), null, Timeout.Infinite, false);
        try
        {
            app.Run();
        }
        finally
        {
            registration.Unregister(null);
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        sources = new WindowsDevices(Dispatcher);
        sources.Changed += Tick;

        window.SaveRequested += SaveAndShowReadings;
        window.RefreshRequested += Refresh;
        window.ExitRequested += ExitToDesktop;
        window.CanHideToOverlay = settings.ShowPanel;
        CreateOverlayMenu();
        panel.OpenRequested += () => OpenWindow(settingsPage: false);
        panel.ContextMenuRequested += OpenOverlayMenu;
        shellEvents = new ShellOverlayEvents(Dispatcher, UpdateOverlay);
        if (GetConsoleCP() != 0)
        {
            Console.CancelKeyPress += ConsoleInterrupted;
            consoleHandlerRegistered = true;
        }
        SystemEvents.PowerModeChanged += PowerChanged;
        timer.Tick += (_, _) => Tick();
        timer.Start();
        overlayTimer.Tick += (_, _) => UpdateOverlay();
        overlayTimer.Start();
        Tick();

        if (!settings.ShowPanel)
            OpenWindow(settingsPage: false);
    }

    private void CreateOverlayMenu()
    {
        menu = new Forms.ContextMenuStrip();
        menu.Closed += (_, _) => panel.RestoreFocusAfterMenu();
        menu.Items.Add("設定", null, (_, _) => OpenWindow(settingsPage: true));
        moveMenu = new Forms.ToolStripMenuItem("表示するモニター");
        menu.Items.Add(moveMenu);
        var positionMenu = new Forms.ToolStripMenuItem("表示位置");
        foreach (var choice in OverlayPositionChoice.All)
        {
            var item = new Forms.ToolStripMenuItem(choice.Label);
            item.Click += (_, _) =>
            {
                if (Save(settings with { Position = choice.Position }) && window.IsVisible)
                    window.LoadSettings(settings);
            };
            positionMenu.DropDownItems.Add(item);
            positionMenuItems.Add(choice.Position, item);
        }
        menu.Items.Add(positionMenu);
        menu.Items.Add("今すぐ更新", null, (_, _) => Refresh());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("終了 (Exit)", null, (_, _) => ExitToDesktop());
    }

    private void OpenOverlayMenu(System.Drawing.Point position)
    {
        if (menu is null || moveMenu is null)
            return;

        while (moveMenu.DropDownItems.Count > 0)
        {
            var item = moveMenu.DropDownItems[0];
            moveMenu.DropDownItems.RemoveAt(0);
            item.Dispose();
        }
        foreach (var display in OverlayDisplays.Choices())
        {
            var item = new Forms.ToolStripMenuItem(display.Label)
            {
                Checked = string.Equals(settings.MonitorDeviceName, display.DeviceName, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += (_, _) =>
            {
                if (Save(settings with { MonitorDeviceName = display.DeviceName }) && window.IsVisible)
                    window.LoadSettings(settings);
            };
            moveMenu.DropDownItems.Add(item);
        }
        foreach (var (positionChoice, item) in positionMenuItems)
            item.Checked = settings.Position == positionChoice;

        panel.ActivateForMenu();
        menu.Show(position);
    }

    private void OpenWindow(bool settingsPage)
    {
        if (settingsPage || !window.IsVisible)
            window.LoadSettings(settings);
        window.Open(settingsPage);
        Paint();
    }

    private void SaveAndShowReadings(AppSettings update)
    {
        if (Save(update))
            OpenWindow(settingsPage: false);
    }

    private bool Save(AppSettings update)
    {
        try
        {
            update.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            window.Open(settings: true);
            window.SaveFailed("設定を保存できませんでした。保存先のアクセス権または空き容量を確認してください。");
            return false;
        }

        settings = update;
        window.CanHideToOverlay = settings.ShowPanel;
        Paint();
        return true;
    }

    private void Refresh()
    {
        monitor.Refresh();
        Tick();
    }

    private void Tick()
    {
        if (sources is not null)
            monitor.Tick(sources.Snapshot());
        Paint();
    }

    private void UpdateOverlay()
    {
        panel.Update(monitor.Statuses, settings);
        shellEvents?.WatchTaskbar(panel.TaskbarHandle);
    }

    private void Paint()
    {
        UpdateOverlay();
        if (window.IsVisible)
            window.SetReadings(monitor.Statuses, sources?.Ready ?? true, sources?.DiscoveryFailed ?? false, panel.Status);
    }

    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume)
            return;

        Dispatcher.BeginInvoke(() =>
        {
            monitor.Refresh(invalidate: true);
            Tick();
        });
    }

    private void ConsoleInterrupted(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Send, ExitToDesktop);
    }

    private void ExitToDesktop()
    {
        if (Dispatcher.HasShutdownStarted)
            return;

        window.Exiting = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (consoleHandlerRegistered)
            Console.CancelKeyPress -= ConsoleInterrupted;
        timer.Stop();
        overlayTimer.Stop();
        SystemEvents.PowerModeChanged -= PowerChanged;
        if (sources is not null)
        {
            sources.Changed -= Tick;
            sources.Dispose();
        }
        shellEvents?.Dispose();
        menu?.Dispose();
        panel.Dispose();
        base.OnExit(e);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        window.Exiting = true;
        base.OnSessionEnding(e);
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetConsoleCP();
}
