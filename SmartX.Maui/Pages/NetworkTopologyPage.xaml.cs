// Network Topology and Mesh Routing page (IIE, 2026).
//
// The page is a singleton like CommandStreamPage, so it keeps its state when
// the user navigates away and back. Polling stops while the page is hidden
// (Microsoft Docs, 2026).

using System.Collections.ObjectModel;
using SmartX.Maui.Charts;
using SmartX.Maui.Models;
using SmartX.Maui.Services;

namespace SmartX.Maui.Pages;

public partial class NetworkTopologyPage : ContentPage
{
    private readonly ApiService _api;
    private readonly TopologyDrawable _map = new();
    private readonly TimelineDrawable _chart = new();
    private IDispatcherTimer? _timer;
    private bool _isRefreshing;

    // What the operator has chosen (null = nothing yet).
    private string? _selectedId;
    private string? _selectedSensor;

    // Lists the chips and the history log are bound to.
    public ObservableCollection<string> DeviceIds { get; } = new();
    public ObservableCollection<string> SensorNames { get; } = new();
    public ObservableCollection<string> HistoryLines { get; } = new();

    public NetworkTopologyPage(ApiService api)
    {
        InitializeComponent();
        _api = api;

        MapView.Drawable = _map;
        HistoryChart.Drawable = _chart;

        BindableLayout.SetItemsSource(DeviceChips, DeviceIds);
        BindableLayout.SetItemsSource(SensorChips, SensorNames);
        BindableLayout.SetItemsSource(HistoryList, HistoryLines);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        // Created once and restarted, so coming back to the page never
        // stacks duplicate timers.
        if (_timer is null)
        {
            _timer = Dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(2);
            _timer.Tick += async (s, e) => await RefreshAsync();
        }

        _timer.Start();
        _ = RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _timer?.Stop();
    }

    // ------------------------------------------------------------ polling

    // Fetch the mesh, hand it to the drawable and redraw.
    private async Task RefreshAsync()
    {
        if (_isRefreshing) return;
        _isRefreshing = true;

        try
        {
            var snapshot = await _api.GetTopologyAsync();

            if (snapshot is null)
            {
                StatusLabel.Text = "API offline - start SmartX.Api and the simulator.";
                return;
            }

            _map.Snapshot = snapshot;
            MapView.Invalidate();   // tells the GraphicsView to call Draw again

            StatusLabel.Text = $"Live - updated {DateTime.Now:HH:mm:ss}";
            DevicesLabel.Text =
                $"{snapshot.Nodes.Count} devices   |   Down: {snapshot.Down}   |   Cut off: {snapshot.CutOff}";

            double saved = snapshot.FullCost > 0
                ? (1 - snapshot.TreeCost / snapshot.FullCost) * 100
                : 0;
            RoutingLabel.Text =
                $"Spanning tree cost {snapshot.TreeCost:0.##} of {snapshot.FullCost:0.##} (saves {saved:0.#}%)";

            // Failed devices: anything that is not Connected.
            var failed = snapshot.Nodes.Where(n => n.Status != "Connected").ToList();
            FailedLabel.Text = failed.Count == 0
                ? "All devices are reachable."
                : string.Join("\n", failed.Select(n => $"{n.Status.ToUpper()}: {n.Id} ({n.Location})"));

            FillDeviceList(snapshot);

            // Keep the traced route fresh, so a re-route shows up live.
            if (_selectedId is not null)
                await ShowRouteAsync(_selectedId);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    // Fill the device chips once, and again only if the device count changes.
    private void FillDeviceList(TopologySnapshot snapshot)
    {
        var ids = snapshot.Nodes
            .Where(n => n.Id != "GATEWAY")
            .Select(n => n.Id)
            .OrderBy(id => id)
            .ToList();

        if (ids.Count == DeviceIds.Count) return;

        DeviceIds.Clear();
        foreach (var id in ids)
            DeviceIds.Add(id);
    }

    // ------------------------------------------------ BFS and DFS buttons

    private async void OnBfsClicked(object? sender, EventArgs e) => await RunTraversalAsync("bfs");
    private async void OnDfsClicked(object? sender, EventArgs e) => await RunTraversalAsync("dfs");

    private async Task RunTraversalAsync(string mode)
    {
        var result = await _api.GetTraversalAsync(mode);
        if (result is null)
        {
            TraversalLabel.Text = "API offline.";
            return;
        }

        TraversalLabel.Text =
            $"{mode.ToUpper()} visit order ({result.Order.Count} reachable):\n" +
            string.Join(" -> ", result.Order.Select(TopologyDrawable.ShortName));
        TraversalNote.Text =
            $"Down: {Names(result.Down)}   |   Cut off: {Names(result.CutOff)}";
    }

    private static string Names(List<string> ids) =>
        ids.Count == 0 ? "none" : string.Join(", ", ids.Select(TopologyDrawable.ShortName));

    // --------------------------------------------- Prim and Kruskal buttons

    private async void OnPrimClicked(object? sender, EventArgs e) => await RunMstAsync("prim");
    private async void OnKruskalClicked(object? sender, EventArgs e) => await RunMstAsync("kruskal");

    private async Task RunMstAsync(string algorithm)
    {
        var result = await _api.GetMstAsync(algorithm);
        if (result is null)
        {
            MstLabel.Text = "API offline.";
            return;
        }

        bool match = Math.Abs(result.PrimTotal - result.KruskalTotal) < 0.001;
        MstLabel.Text =
            $"{result.Algorithm}: {result.Links.Count} links, total cost {result.TotalCost:0.##} " +
            $"(full mesh {result.FullCost:0.##}, saves {result.SavedPercent:0.#}%)\n" +
            $"Prim total {result.PrimTotal:0.##}  |  Kruskal total {result.KruskalTotal:0.##}  -  " +
            (match ? "they match" : "they DIFFER");
    }

    // ------------------------------------------------------- route tracer

    // A device chip was tapped: trace its route and load its sensors.
    private async void OnDeviceChipClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { Text: string mac }) return;

        _selectedId = mac;
        await ShowRouteAsync(mac);
        await LoadSensorTypesAsync(mac);
    }

    private async Task ShowRouteAsync(string mac)
    {
        var route = await _api.GetRouteAsync(mac);

        if (route is null || route.Path.Count == 0)
        {
            _map.HighlightPath = new List<string>();
            RouteLabel.Text = route is null
                ? $"Device {mac}: no route data."
                : $"Device {mac} is {route.Status}: no route to the gateway.";
        }
        else
        {
            _map.HighlightPath = route.Path;
            RouteLabel.Text =
                $"Device {mac}\nPath: " + string.Join(" -> ", route.Path.Select(TopologyDrawable.ShortName)) +
                $"\nCost {route.Cost:0.##} over {route.Hops} hops";

            if (route.Rerouted)
                RouteLabel.Text +=
                    "\nREROUTED - normal path was: " +
                    string.Join(" -> ", route.NormalPath.Select(TopologyDrawable.ShortName));
        }

        MapView.Invalidate();
    }

    // ---------------------------------------------------------- history log

    // The sensors a device really has are the keys of its history.
    private async Task LoadSensorTypesAsync(string mac)
    {
        var history = await _api.GetHistoryAsync(mac, 1);
        var sensors = history?.Keys.ToList() ?? new List<string>();

        SensorNames.Clear();
        foreach (var s in sensors)
            SensorNames.Add(s);

        _selectedSensor = sensors.FirstOrDefault();

        EvidenceLabel.Text = _selectedSensor is null
            ? "This device has no numeric history yet."
            : $"Sensor {_selectedSensor} selected. Press a time window to query the AVL tree.";
    }

    // A sensor chip was tapped.
    private void OnSensorChipClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { Text: string name }) return;

        _selectedSensor = name;
        EvidenceLabel.Text = $"Sensor {name} selected. Press a time window to query the AVL tree.";
    }

    private async void OnHistory10Clicked(object? sender, EventArgs e) => await LoadHistoryAsync(10);
    private async void OnHistory60Clicked(object? sender, EventArgs e) => await LoadHistoryAsync(60);
    private async void OnHistoryAllClicked(object? sender, EventArgs e) => await LoadHistoryAsync(null);

    // seconds = null means no lower time limit.
    private async Task LoadHistoryAsync(int? seconds)
    {
        if (_selectedId is null || _selectedSensor is null)
        {
            EvidenceLabel.Text = "Tap a device and a sensor first.";
            return;
        }

        DateTime? from = seconds is int s ? DateTime.UtcNow.AddSeconds(-s) : null;
        var result = await _api.GetHistoryRangeAsync(_selectedId, _selectedSensor, from, null);

        if (result is null)
        {
            EvidenceLabel.Text = "No history for that sensor yet.";
            return;
        }

        _chart.Points = result.Points;
        HistoryChart.Invalidate();

        // The proof: how many nodes the tree touched compared with what it stores.
        EvidenceLabel.Text =
            $"{result.Points.Count} readings returned  |  tree stores {result.TreeSize}  |  " +
            $"tree height {result.TreeHeight}  |  nodes visited {result.NodesVisited}";

        HistoryLines.Clear();
        foreach (var p in result.Points.TakeLast(20).Reverse())
            HistoryLines.Add($"{p.Timestamp.ToLocalTime():HH:mm:ss}   {p.Value:0.##}");
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. .NET MAUI Shell navigation. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/maui/fundamentals/shell/navigation> [Accessed ...].
*/