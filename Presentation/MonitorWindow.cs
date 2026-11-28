using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using PeripheralBatteryMonitor.Configuration;
using PeripheralBatteryMonitor.Monitoring;
using PeripheralBatteryMonitor.Presentation.Overlay;

namespace PeripheralBatteryMonitor.Presentation;

internal sealed class MonitorWindow : Window
{
    private readonly TabControl tabs = new();
    private readonly StackPanel readings = new();
    private readonly TextBlock discovery = new() { TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox showPanel = new() { Content = "残量オーバーレイを表示", Margin = new Thickness(0, 0, 0, 12) };
    private readonly ComboBox monitor = new()
    {
        DisplayMemberPath = nameof(OverlayDisplay.Label),
        Margin = new Thickness(0, 3, 0, 12)
    };
    private readonly ComboBox position = new()
    {
        ItemsSource = OverlayPositionChoice.All,
        DisplayMemberPath = nameof(OverlayPositionChoice.Label),
        SelectedValuePath = nameof(OverlayPositionChoice.Position),
        Margin = new Thickness(0, 3, 0, 12)
    };
    private readonly TextBlock error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private (string Name, string Value, string Detail, string Time)[] lastRows = [];

    public event Action<AppSettings>? SaveRequested;
    public event Action? RefreshRequested;
    public event Action? ExitRequested;
    public bool CanHideToOverlay { get; set; } = true;
    public bool Exiting { get; set; }

    public MonitorWindow()
    {
        Title = "周辺機器の残量";
        Width = 490;
        Height = 360;
        MinWidth = 360;
        MinHeight = 265;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(FontFamilyProperty, SystemFonts.MessageFontFamilyKey);
        SetResourceReference(FontSizeProperty, SystemFonts.MessageFontSizeKey);
        Language = XmlLanguage.GetLanguage(CultureInfo.CurrentUICulture.IetfLanguageTag);
        Content = tabs;

        var overview = new DockPanel { Margin = new Thickness(16) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        actions.Children.Add(CreateButton("今すぐ更新", () => RefreshRequested?.Invoke()));
        DockPanel.SetDock(actions, Dock.Top);
        overview.Children.Add(actions);
        discovery.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(discovery, Dock.Top);
        overview.Children.Add(discovery);
        overview.Children.Add(new ScrollViewer { Content = readings, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        tabs.Items.Add(new TabItem { Header = "残量", Content = overview });

        var settings = new StackPanel { Margin = new Thickness(16) };
        settings.Children.Add(showPanel);
        var monitorLabel = new Label { Content = "表示するモニター", Target = monitor, Padding = new Thickness(0) };
        settings.Children.Add(monitorLabel);
        settings.Children.Add(monitor);
        settings.Children.Add(new Label { Content = "表示位置", Target = position, Padding = new Thickness(0) });
        settings.Children.Add(position);
        settings.Children.Add(new TextBlock
        {
            Text = "接続中の機器を自動で検出します。常時表示には残量を取得できた機器が最大3台並びます。",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });
        settings.Children.Add(CreateButton("保存", () =>
        {
            error.Text = "";
            SaveRequested?.Invoke(new AppSettings(showPanel.IsChecked == true, (monitor.SelectedItem as OverlayDisplay)?.DeviceName,
                (position.SelectedItem as OverlayPositionChoice)?.Position ?? OverlayPosition.Taskbar));
        }));
        settings.Children.Add(error);
        tabs.Items.Add(new TabItem
        {
            Header = "設定",
            Content = new ScrollViewer { Content = settings, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        });

        StateChanged += (_, _) =>
        {
            if (CanHideToOverlay && WindowState == WindowState.Minimized)
                Hide();
        };
        Closing += (_, args) =>
        {
            if (Exiting)
                return;
            args.Cancel = true;
            if (CanHideToOverlay)
                Hide();
            else
                Dispatcher.BeginInvoke(() => ExitRequested?.Invoke());
        };
    }

    public void Open(bool settings)
    {
        tabs.SelectedIndex = settings ? 1 : 0;
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    public void LoadSettings(AppSettings settings)
    {
        showPanel.IsChecked = settings.ShowPanel;
        var choices = OverlayDisplays.Choices().ToList();
        var selected = choices.Find(display => string.Equals(display.DeviceName, settings.MonitorDeviceName, StringComparison.OrdinalIgnoreCase));
        if (selected is null)
        {
            selected = new OverlayDisplay(settings.MonitorDeviceName, "保存済みのモニター（未接続）");
            choices.Add(selected);
        }
        monitor.ItemsSource = choices;
        monitor.SelectedItem = selected;
        position.SelectedValue = settings.Position;
        error.Text = "";
    }

    public void SetReadings(IReadOnlyList<DeviceStatus> statuses, bool ready, bool failed, string panelStatus)
    {
        string deviceStatus = failed ? "一部の機器を検出できませんでした。"
            : ready ? "" : "接続中の機器を確認しています…";
        discovery.Text = string.Join("\n", new[] { deviceStatus, panelStatus }.Where(text => text.Length > 0));
        discovery.Visibility = discovery.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var now = DateTimeOffset.Now;
        var rows = statuses.Select(status => (
            Name: status.Device.Name,
            Value: status.Display(now),
            Detail: string.IsNullOrEmpty(status.Explanation)
                ? status.Device.Route : $"{status.Device.Route} · {status.Explanation}",
            Time: status.LastReadAt is DateTimeOffset at ? $"最終取得 {at:G} · {status.LastValue}" : "取得履歴なし"
        )).ToArray();
        if (rows.Length > 0 && rows.SequenceEqual(lastRows))
            return;

        lastRows = rows;
        readings.Children.Clear();
        if (rows.Length == 0)
        {
            if (ready)
                readings.Children.Add(new TextBlock { Text = "表示できる接続中の機器がありません。" });
            return;
        }

        foreach (var row in rows)
        {
            var card = new StackPanel();
            var heading = new DockPanel { LastChildFill = true };
            var value = new TextBlock { Text = row.Value, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(value, Dock.Right);
            heading.Children.Add(value);
            heading.Children.Add(new TextBlock { Text = row.Name, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            card.Children.Add(heading);
            card.Children.Add(new TextBlock { Text = row.Detail, TextWrapping = TextWrapping.Wrap });
            card.Children.Add(new TextBlock { Text = row.Time, FontSize = 12, Foreground = SystemColors.GrayTextBrush });
            readings.Children.Add(new Border
            {
                Child = card,
                BorderBrush = SystemColors.ControlDarkBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 8, 0, 10)
            });
        }
    }

    private static Button CreateButton(string label, Action click)
    {
        var button = new Button
        {
            Content = label,
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(9, 4, 9, 4)
        };
        button.Click += (_, _) => click();
        return button;
    }

    public void SaveFailed(string message) => error.Text = message;
}
