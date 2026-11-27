// Real-Time Command Stream and History page (IIE, 2026).
//
// The page is registered as a singleton, so its search text, filters,
// selected device and lists survive navigating to other pages and back.
// Polling stops while the page is hidden and resumes when it returns.

using System.Collections.ObjectModel;
using SmartX.Maui.Charts;
using SmartX.Maui.Models;
using SmartX.Maui.Services;

namespace SmartX.Maui.Pages;

public partial class CommandStreamPage : ContentPage
{
    private readonly ApiService _api;
    private IDispatcherTimer? _timer;
    private bool _isRefreshing;
    private bool _isLive = true;

    // Current search / filter state.
    private string _query = string.Empty;
    private string? _category;
    private string _alertFilter = string.Empty;
    private string? _selectedMac;

    private static readonly string[] Categories = { "All categories", "Environmental", "Power Consumption", "Actuator" };

    // Rows are kept and updated in place, found by MAC in O(1)
    // (Microsoft Docs, 2026).
    private readonly Dictionary<string, DeviceItem> _deviceItems = new(StringComparer.Ordinal);

    private readonly TimelineDrawable _chart = new();

    public ObservableCollection<DeviceItem> Devices { get; } = new();
    public ObservableCollection<Insight> Insights { get; } = new();
    public ObservableCollection<ProcessedPacket> Packets { get; } = new();
    public ObservableCollection<AlertEvent> Events { get; } = new();
    public ObservableCollection<CommandRecord> StackItems { get; } = new();

    // Change signatures so lists are only rebuilt when their content changed.
    private string _insightSignature = string.Empty;
    private string _eventSignature = string.Empty;
    private string _stackSignature = string.Empty;

    public CommandStreamPage(ApiService api)
    {
        InitializeComponent();
        _api = api;

        BindableLayout.SetItemsSource(DeviceList, Devices);
        BindableLayout.SetItemsSource(InsightList, Insights);
        BindableLayout.SetItemsSource(PacketList, Packets);
        BindableLayout.SetItemsSource(EventList, Events);
        BindableLayout.SetItemsSource(StackList, StackItems);

        ChartView.Drawable = _chart;

        CategoryPicker.ItemsSource = Categories;
        CategoryPicker.SelectedIndex = 0;
        HighlightAlertFilter();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        // Timer is created once and restarted, so returning to the page never
        // stacks duplicate timers (Microsoft Docs, 2026).
        if (_timer is null)
        {
            _timer = Dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(2);
            _timer.Tick += async (s, e) => await RefreshAsync();
        }

        if (_isLive) _timer.Start();
        _ = RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _timer?.Stop();
    }

    // ------------------------------------------------------------ polling

    private async Task RefreshAsync()
    {
        if (_isRefreshing) return;
        _isRefreshing = true;

        try
        {
            // All requests run in parallel (Microsoft Docs, 2026).
            var statsTask = _api.GetStreamStatsAsync();
            var insightsTask = _api.GetInsightsAsync(6);
            var devicesTask = _api.SearchDevicesAsync(_query, _category, _alertFilter, log: false);
            var packetsTask = _api.GetRecentPacketsAsync(20);
            var alertsTask = _api.GetAlertsAsync(15);
            var stackTask = _api.GetCommandStackAsync(5);

            await Task.WhenAll(statsTask, insightsTask, devicesTask, packetsTask, alertsTask, stackTask);

            var stats = statsTask.Result;
            SetStatus(stats is not null);
            if (stats is null)
            {
                LastUpdatedLabel.Text = $"API unreachable at {DateTime.Now:HH:mm:ss} - is SmartX.Api running?";
                return;
            }

            ShowStats(stats);
            if (insightsTask.Result is { } insights) ShowInsights(insights);
            if (devicesTask.Result is { } devices) SyncDevices(devices);
            if (packetsTask.Result is { } packets) ReplaceAll(Packets, packets);
            if (alertsTask.Result is { } alerts) ShowEvents(alerts);
            if (stackTask.Result is { } stack) ShowStack(stack);

            await RefreshDetailAsync();

            LastUpdatedLabel.Text = _isLive
                ? $"Live - updated {DateTime.Now:HH:mm:ss}, refreshing every 2s"
                : $"Paused - last updated {DateTime.Now:HH:mm:ss}";
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private void ShowStats(StreamStats stats)
    {
        StandardDepthLabel.Text = stats.Pipeline.StandardDepth.ToString();
        PriorityDepthLabel.Text = stats.Pipeline.PriorityDepth.ToString();
        BypassLabel.Text = stats.Pipeline.CriticalBypasses.ToString();
        WaitLabel.Text = $"{stats.Pipeline.AvgStandardWaitMs:0} / {stats.Pipeline.AvgPriorityWaitMs:0}";
        FaultsLabel.Text = stats.Alerts.ActiveFaults.ToString();
        OfflineLabel.Text = stats.Alerts.Disconnected.ToString();
        DuplicatesLabel.Text = stats.Alerts.DuplicatesSuppressed.ToString();
    }

    private void ShowInsights(List<Insight> insights)
    {
        string signature = string.Join("|", insights.Select(i => i.Id + i.Title + i.Detail));
        if (signature == _insightSignature) return;
        _insightSignature = signature;
        ReplaceAll(Insights, insights);
    }

    private void ShowEvents(AlertSnapshot alerts)
    {
        string signature = string.Join("|", alerts.RecentEvents.Select(e => $"{e.Timestamp.Ticks}{e.DeviceId}{e.Type}"));
        if (signature == _eventSignature) return;
        _eventSignature = signature;
        ReplaceAll(Events, alerts.RecentEvents);
    }

    private void ShowStack(CommandStack stack)
    {
        StackTitleLabel.Text = $"Undo stack - {stack.Depth} command(s), top = next to undo";
        UndoButton.IsEnabled = stack.Depth > 0;

        string signature = string.Join("|", stack.Top.Select(c => c.Id));
        if (signature == _stackSignature) return;
        _stackSignature = signature;
        ReplaceAll(StackItems, stack.Top);
    }

    private static void ReplaceAll<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items) target.Add(item);
    }

    // Updates rows in place, adds new ones, removes missing ones and keeps
    // the API's order (offline and critical devices first).
    private void SyncDevices(List<DeviceSnapshot> devices)
    {
        var wanted = new HashSet<string>(devices.Select(d => d.Mac), StringComparer.Ordinal);

        for (int i = Devices.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(Devices[i].Mac))
            {
                _deviceItems.Remove(Devices[i].Mac);
                Devices.RemoveAt(i);
            }
        }

        for (int i = 0; i < devices.Count; i++)
        {
            var snapshot = devices[i];
            if (!_deviceItems.TryGetValue(snapshot.Mac, out var item))
            {
                item = new DeviceItem();
                item.Update(snapshot);
                _deviceItems[snapshot.Mac] = item;
                Devices.Insert(Math.Min(i, Devices.Count), item);
            }
            else
            {
                item.Update(snapshot);
                int current = Devices.IndexOf(item);
                if (current != i && i < Devices.Count)
                    Devices.Move(current, i);
            }

            item.IsSelected = snapshot.Mac == _selectedMac;
        }

        ResultCountLabel.Text = $"{devices.Count} device(s)";
    }

    // ------------------------------------------------------------ detail

    private async Task RefreshDetailAsync()
    {
        if (_selectedMac is null)
        {
            NoSelectionLabel.IsVisible = true;
            DetailPanel.IsVisible = false;
            return;
        }

        var deviceTask = _api.GetDeviceAsync(_selectedMac, log: false);
        var historyTask = _api.GetHistoryAsync(_selectedMac, 90);
        await Task.WhenAll(deviceTask, historyTask);

        var device = deviceTask.Result;
        if (device is null) return;

        NoSelectionLabel.IsVisible = false;
        DetailPanel.IsVisible = true;

        DetailMacLabel.Text = device.Mac;
        DetailLocationLabel.Text = $"{device.Location}  |  {device.Category}  |  {device.PacketCount} packets";
        DetailReadingsLabel.Text = device.LatestReadings.Count == 0
            ? "No readings yet."
            : string.Join("   ", device.LatestReadings.Select(r => DeviceItem.FormatReading(r.Key, r.Value)));

        var status = new DeviceItem();
        status.Update(device);
        DetailStatusLabel.Text = status.StatusText;
        DetailStatusLabel.TextColor = status.StatusColor;
        DetailStatusPill.BackgroundColor = status.StatusBackground;

        DetailAlertLabel.IsVisible = !string.IsNullOrEmpty(device.AlertReason);
        DetailAlertLabel.Text = device.AlertReason ?? string.Empty;

        OverrideLabel.Text = device.Overrides.Count == 0
            ? "Automatic control (no manual override)"
            : "Manual override: " + string.Join(", ", device.Overrides.Select(o => $"{o.Key} {(o.Value ? "ON/OPEN" : "OFF/CLOSED")}"));

        bool hasValve = device.Category == "Actuator" || device.Actuators.ContainsKey("Valve");
        bool hasRelay = device.Category == "Power Consumption" || device.Actuators.ContainsKey("Relay");
        ValveControls.IsVisible = hasValve;
        RelayControls.IsVisible = hasRelay;

        if (historyTask.Result is { } history)
            ShowChart(history);
    }

    private void ShowChart(Dictionary<string, List<HistoryPoint>> history)
    {
        // Pick the most meaningful sensor for this device.
        string? sensor = new[] { "Moisture", "Wattage", "Valve", "Relay" }.FirstOrDefault(history.ContainsKey)
                         ?? history.Keys.FirstOrDefault();

        if (sensor is null)
        {
            _chart.Points = Array.Empty<HistoryPoint>();
            ChartTitleLabel.Text = "Timeline - no history yet";
        }
        else
        {
            _chart.Points = history[sensor];
            (_chart.LowThreshold, _chart.HighThreshold, _chart.Unit) = sensor switch
            {
                "Moisture" => ((double?)20, (double?)90, "%"),
                "Wattage" => ((double?)null, (double?)500, "W"),
                _ => ((double?)null, (double?)null, string.Empty)
            };
            ChartTitleLabel.Text = $"{sensor} timeline - last {history[sensor].Count} readings (sorted by timestamp)";
        }

        ChartView.Invalidate();
    }

    // ------------------------------------------------------------ search / filter

    private async void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
    {
        _query = e.NewTextValue ?? string.Empty;
        await RefreshAsync();
    }

    // Enter / search button = a deliberate search, so it is logged for the
    // suggestion engine.
    private async void OnSearchButtonPressed(object? sender, EventArgs e)
    {
        _query = DeviceSearchBar.Text ?? string.Empty;
        var results = await _api.SearchDevicesAsync(_query, _category, _alertFilter, log: true);
        if (results is not null) SyncDevices(results);
    }

    private async void OnCategoryChanged(object? sender, EventArgs e)
    {
        _category = CategoryPicker.SelectedIndex <= 0 ? null : Categories[CategoryPicker.SelectedIndex];
        await RefreshAsync();
    }

    private async void OnAlertFilterClicked(object? sender, EventArgs e)
    {
        if (sender is Button button)
        {
            _alertFilter = button.CommandParameter as string ?? string.Empty;
            HighlightAlertFilter();
            await RefreshAsync();
        }
    }

    private void HighlightAlertFilter()
    {
        foreach (var button in new[] { AlertAllButton, AlertCriticalButton, AlertWarningButton, AlertOfflineButton, AlertNormalButton })
        {
            bool active = (button.CommandParameter as string ?? string.Empty) == _alertFilter;
            button.BackgroundColor = active ? Color.FromArgb("#1F4E79") : Color.FromArgb("#f0f0f0");
            button.TextColor = active ? Colors.White : Color.FromArgb("#333333");
        }
    }

    private async void OnDeviceTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is DeviceItem item)
            await SelectDeviceAsync(item.Mac);
    }

    private async Task SelectDeviceAsync(string mac)
    {
        _selectedMac = mac;
        foreach (var d in Devices) d.IsSelected = d.Mac == mac;

        // log=true records that the operator inspected this device.
        await _api.GetDeviceAsync(mac, log: true);
        await RefreshDetailAsync();
    }

    // ------------------------------------------------------------ commands

    private async Task SendCommandAsync(CommandRequest request)
    {
        var (ok, message) = await _api.SendCommandAsync(request);
        ShowFeedback(ok, message);
        await RefreshAsync();
    }

    private Task SendForSelectedAsync(string actuator, bool? state)
    {
        if (_selectedMac is null)
        {
            ShowFeedback(false, "Select a device first.");
            return Task.CompletedTask;
        }

        return SendCommandAsync(new CommandRequest { DeviceId = _selectedMac, Actuator = actuator, State = state });
    }

    private async void OnOpenValveClicked(object? sender, EventArgs e) => await SendForSelectedAsync("Valve", true);
    private async void OnCloseValveClicked(object? sender, EventArgs e) => await SendForSelectedAsync("Valve", false);
    private async void OnAutoValveClicked(object? sender, EventArgs e) => await SendForSelectedAsync("Valve", null);
    private async void OnRelayOnClicked(object? sender, EventArgs e) => await SendForSelectedAsync("Relay", true);
    private async void OnRelayOffClicked(object? sender, EventArgs e) => await SendForSelectedAsync("Relay", false);
    private async void OnAutoRelayClicked(object? sender, EventArgs e) => await SendForSelectedAsync("Relay", null);

    private async void OnShutAllValvesClicked(object? sender, EventArgs e) =>
        await SendCommandAsync(new CommandRequest { Actuator = "Valve", State = false, AllDevices = true });

    private async void OnAllValvesAutoClicked(object? sender, EventArgs e) =>
        await SendCommandAsync(new CommandRequest { Actuator = "Valve", State = null, AllDevices = true });

    private async void OnUndoClicked(object? sender, EventArgs e)
    {
        var (ok, message) = await _api.UndoAsync();
        ShowFeedback(ok, message);
        await RefreshAsync();
    }

    private async void OnInsightActionClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is not Insight insight) return;

        if (insight.SuggestedCommand is { } command)
        {
            command.Source = "Suggestion";
            await SendCommandAsync(command);
            if (insight.DeviceId is { } target) await SelectDeviceAsync(target);
        }
        else if (!string.IsNullOrEmpty(insight.SuggestedSearch))
        {
            // Setting the text triggers OnSearchTextChanged.
            DeviceSearchBar.Text = insight.SuggestedSearch;
            await _api.SearchDevicesAsync(insight.SuggestedSearch, _category, _alertFilter, log: true);
        }
        else if (!string.IsNullOrEmpty(insight.DeviceId))
        {
            await SelectDeviceAsync(insight.DeviceId);
        }
    }

    private void ShowFeedback(bool ok, string message)
    {
        CommandFeedbackLabel.IsVisible = true;
        CommandFeedbackLabel.Text = message;
        CommandFeedbackLabel.TextColor = ok ? Color.FromArgb("#2e7d32") : Color.FromArgb("#991b1b");
    }

    // ------------------------------------------------------------ header

    private void OnToggleLiveClicked(object? sender, EventArgs e)
    {
        _isLive = !_isLive;
        if (_isLive) _timer?.Start(); else _timer?.Stop();
        LiveToggleButton.Text = _isLive ? "Pause live updates" : "Resume live updates";
        LastUpdatedLabel.Text = _isLive ? "Resuming..." : $"Paused at {DateTime.Now:HH:mm:ss}";
    }

    private void SetStatus(bool online)
    {
        StatusLabel.Text = online ? "API ONLINE" : "API OFFLINE";
        StatusLabel.TextColor = online ? Color.FromArgb("#2e7d32") : Color.FromArgb("#991b1b");
        StatusPill.BackgroundColor = online ? Color.FromArgb("#D5E8D4") : Color.FromArgb("#F8CECC");
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. Task.WhenAll method. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.threading.tasks.task.whenall> [Accessed 19 October 2026].
*/
