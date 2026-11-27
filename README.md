# Smart-X IoT Gateway — PROG7312 PoE (Parts 1, 2 and 3)

Smart-X is a .NET 10 system that collects, checks and acts on IoT sensor data from a simulated hydroponic facility.

| Layer | Project | What it does |
|---|---|---|
| Backend | `SmartX.Api` | ASP.NET Core Minimal API: sensor registration, telemetry queues, device registry, history, alerts, commands with undo, the suggestion engine, and (Part 3) the AVL-tree history, mesh graph, BFS/DFS and Prim/Kruskal routing |
| Frontend | `SmartX.Maui` | .NET MAUI app: landing page, registration form, telemetry dashboard (Part 1), Real-Time Command Stream (Part 2) and Network Topology dashboard (Part 3) |
| Devices | `SmartX.Simulator` | Console app that behaves like a fleet of ESP32 nodes and sends telemetry to the API over HTTP (Part 2) |
| Tests | `SmartX.Tests` | xUnit tests for the data structures (Parts 2 and 3) |

The app talks to the backend over HTTP on **port 5000**. There's no database — everything lives in memory while the API is running.

## Demo videos

**[Watch the Part 1 demo on YouTube](https://youtu.be/ziT9EdiiUUw)**

**[Watch the Part 2 demo on YouTube](https://youtu.be/K2UCmpw8FQ4)**

**Part 3 demo:** *(add the YouTube link here)*

---

## 1. What You'll Need

| Requirement | How to check |
|---|---|
| .NET 10 SDK | `dotnet --version` |
| .NET MAUI workload | `dotnet workload list` |
| Windows 10 build 19041 or newer (to run the MAUI app on desktop) | — |
| Docker Desktop (optional — only if you want to run the API in a container) | `docker --version` |

If the MAUI workload isn't installed yet:

```powershell
dotnet workload install maui
```

---

## 2. Restore and Build

From the solution root (the `SmartX` folder that contains `SmartX.slnx`):

```powershell
dotnet restore
dotnet build
```

This builds all projects. To build only the backend pieces:

```powershell
dotnet build SmartX.Api
dotnet build SmartX.Simulator
```

> If a build fails with **MSB3027 / MSB3021** (file locked), the API is still running. Stop it with Ctrl+C and build again.

---

## 3. Run the Backend API

```powershell
cd SmartX.Api
dotnet run
```

The API starts on **http://localhost:5000** and opens Swagger automatically.

| URL | What you'll see |
|---|---|
| http://localhost:5000/swagger | Interactive API explorer |
| http://localhost:5000/openapi/v1.json | Raw OpenAPI document |

Keep this terminal open. Swagger only shows up in the Development environment.

### Running the API in Docker instead

```powershell
docker compose up --build                         # API only
docker compose --profile simulator up --build     # API + simulated device fleet
```

The API still ends up on **http://localhost:5000**, so the MAUI client doesn't need any changes. Uploaded files get saved to `SmartX.Api/Uploads` on your machine. Inside Docker the simulator runs without keyboard controls and injects a random spike every 20 seconds.

---

## 4. Run the Device Simulator

Open a **second** terminal in the `SmartX` folder:

```powershell
dotnet run --project SmartX.Simulator
```

It registers 9 virtual ESP32 devices (3 zones × moisture sensor, power meter, irrigation valve) and sends a reading from each one every second, through the same REST endpoints a real device would use.

| Key | What it does |
|---|---|
| `S` | Power spike or sudden moisture drop on a random device |
| `D` | Silence a random device (simulated disconnect) |
| `R` | Reconnect all silenced devices |
| `F` | Storm: 500 normal packets as fast as possible, then one critical spike |
| `Q` | Quit |

Useful options (put them after `--`):

```powershell
dotnet run --project SmartX.Simulator -- --spike-every 15          # automatic spikes
dotnet run --project SmartX.Simulator -- --storm 2000              # storm 5 s after start
dotnet run --project SmartX.Simulator -- --disconnect 24:6F:28:02:00:01
dotnet run --project SmartX.Simulator -- --help
```

The simulated devices behave like real ones: moisture drops as water evaporates, each valve opens automatically below 28 % and closes above 70 %, the pump draws extra power while the valve is open, and the pump only runs while its relay is on. Every second the devices also read back any operator overrides from the API and obey them.

---

## 5. Run the MAUI Client

Open a **third** terminal (the API needs to stay running):

```powershell
cd SmartX.Maui
dotnet build -t:Run -f net10.0-windows10.0.19041.0
```

Or in Visual Studio: set **SmartX.Maui** as the startup project, pick **Windows Machine**, and hit F5.

> **Android emulator:** the app automatically switches its base address to `http://10.0.2.2:5000` — that's the emulator's alias for your host machine. Nothing to configure.

**Start order:** API first, then the simulator, then the app.

---

## 6. Using the App

1. **Landing page** — three architectural pillars, all active: *Sensor Data Ingestion*, *Real-Time Command Stream* and *Network Topology*. The flyout menu has the same options.
2. **Sensor Registration** — enter a MAC address (format `AA:BB:CC:DD:EE:FF`), a deployment location, and a category. Optionally attach a config file or photo, then hit **Register Sensor**.
3. **Telemetry Dashboard** — polls the API every 3 seconds and colour-codes each log line by severity. The anomaly card pulses red when out-of-range readings come in.
4. **Real-Time Command Stream** (Part 2) — refreshes every 2 seconds:
   - **Counters**: standard and priority queue sizes, critical bypasses, average wait per queue, active faults, offline nodes and duplicates suppressed.
   - **Automated Insights**: ranked suggested actions with an **Apply** button.
   - **Devices**: search box plus category and alert-state filters (All / Critical / Warning / Offline / Normal). Tap a device to see its timeline chart and controls.
   - **Manual overrides**: open/close a valve, switch a relay on/off, return to automatic, shut down all valves, and **Undo** with the undo stack shown underneath.
   - **Live packet stream**: every processed packet with the queue it used (critical ones show how many queued packets they jumped ahead of) and the unique alert events.
5. **Network Topology** (Part 3) — refreshes every 2 seconds:
   - **Mesh map**: the gateway on the left and one column per zone. Green thick lines are the spanning tree, grey lines are unused links, the amber line is the route you are tracing. Nodes are green (connected), red (down) or orange (cut off).
   - **Summary**: devices connected, down and cut off, plus the spanning-tree cost against the full mesh.
   - **Failed devices**: a list of devices that are down or cut off.
   - **BFS / DFS** buttons: show which devices the gateway can reach.
   - **Prim / Kruskal** buttons: show the minimum spanning tree and its total cost.
   - **Route tracer and history log**: tap a device to highlight its route to the gateway, then tap a sensor and **Last 10 sec**, **Last 60 sec** or **All** to see its readings and the AVL-tree evidence.

All pages are registered as singletons, so switching between them keeps the search text, filters, selected device and form input.

---

## 7. Testing the Data Structures (Parts 2 and 3)

Start the API, the simulator and the MAUI app first. Simulator MACs follow the pattern `24:6F:28:<zone>:00:<device>`: `…:00:01` is the moisture sensor, `…:00:02` the power meter and `…:00:03` the valve. For example, zone 1 is `24:6F:28:01:00:01` / `02` / `03`.

### Queue<T> and the priority queue — simulate a high-priority alert

**Option A: simulator.** Press **F** in the simulator. It floods the API with 500 normal packets, then sends one 900+ W power spike while the standard queue is still backed up. The simulator prints the backlog size and confirms the spike went into the `Priority` queue. On the Command Stream page, **Critical bypasses** goes up and the spike appears in the live stream as **PRIORITY — jumped ahead of N queued**.

**Option B: Swagger.** Send:

```
POST /api/telemetry/power
{ "deviceId": "24:6F:28:01:00:02", "sensorType": "Wattage", "value": 850, "unit": "W" }
```

The response is `202 Accepted` with `"lane": "Priority"`. A normal reading (e.g. `"value": 150`) comes back with `"lane": "Standard"`. Then check `GET /api/stream/recent`: the critical packet has a non-zero `jumpedAhead` if the queue was busy, and `GET /api/stream/stats` shows `criticalBypasses` and the average wait per queue.

> Each packet takes 10 ms to process (`Pipeline:ProcessingDelayMs` in `appsettings.json`) to imitate a constrained gateway. Without that delay the queue empties too quickly to see the bypass. Set it to `0` to turn it off.

### Stack<T> — undo a command

1. On the Command Stream page, press **Shut down all valves**. The simulator prints `Command received: valve … -> CLOSED` for every valve, and moisture starts falling.
2. Select a valve and press **Open valve**. The undo stack now shows two commands.
3. Press **Undo** twice. The valve command is reverted first, then the shut-down. The simulator prints `-> AUTOMATIC` as each override is removed.

Swagger equivalents: `POST /api/commands` with `{ "actuator": "Valve", "state": false, "allDevices": true }`, then `POST /api/commands/undo`, and `GET /api/commands/stack` to see the stack.

### Dictionary — O(1) device lookup

`GET /api/devices/24:6F:28:01:00:01` returns the device's live state straight from the `Dictionary<string, DeviceState>` keyed by MAC. MACs are normalised first, so `24-6f-28-01-00-01` finds the same device.

### HashSet — duplicate alerts are suppressed

- **Repeated faults**: press **S** until you get a moisture drop. That node keeps sending critical readings for several seconds, but **Active faults** goes up by only one, and **Duplicates suppressed** counts every repeat.
- **Disconnects**: press **D**. After about 15 seconds the watchdog marks the node offline, and the alert list shows a single **OFFLINE** event. The watchdog re-reports it every 5 seconds, and each repeat is suppressed. Press **R** to bring it back (**BACK ONLINE**).

`GET /api/alerts` shows the contents of both sets.

### Suggestion engine — Automated Insights

> Tip: run the simulator with `--zones 1` for this. With only one zone, every moisture drop hits the same sensor, so patterns build up faster.

1. **Recommended** (rule-based, available immediately): press **S** until you get a moisture drop. An insight appears: *Open valve 24:6F:28:0X:00:03*. Press **Apply**. Afterwards, set the valve back to **Automatic** or press **Undo**. If the valve stays forced open, the zone eventually floods past 90 %, which raises a high-moisture alert (also worth showing).
2. **Learned** (from your own behaviour): repeat this at least twice on the same sensor. Each time, after the alert, search for the valve (type part of the MAC and press **Enter**) or open the valve yourself. The engine counts what you did after each alert. Once an action has followed the same alert twice, a **LEARNED** insight with a confidence percentage appears the moment that alert happens again, before you search.
3. **Predicted** (trend analysis): close a zone's valve (or switch off its relay) and let moisture fall. When the reading is under 35 % and the trend line says it will cross 20 % within two minutes, a **PREDICTED** insight warns you early.
4. **Watchlist**: search the same text 3 or more times. If any matching device has an alert, it is highlighted.

`GET /api/insights/patterns` shows the learned table: every alert, how often it happened, and what you did afterwards, with counts and confidence.

### AVL tree — telemetry history (Part 3)

Every device and sensor keeps its readings in a self-balancing AVL tree ordered by timestamp. A time-range query only visits the part of the tree that overlaps the time window.

**Try it:** Network Topology → tap a device → tap a sensor → **Last 10 sec**. The page prints a line like:

`10 readings returned | tree stores 1082 | tree height 11 | nodes visited 17`

That shows the query looked at 17 nodes instead of all 1082. Try **All** to see the difference.

API: `GET /api/history/range?mac=24:6F:28:01:00:01&sensorType=Moisture&from=...&to=...&limit=200`

### Graph — the mesh network (Part 3)

The mesh is a weighted graph (adjacency list). Devices in a zone link to each other, neighbouring zones link together, and the gateway connects to the first and last zone's router. Each link has a cost.

**Try it:** open Network Topology and look at the map. API: `GET /api/topology`

### BFS and DFS — what can the gateway reach? (Part 3)

Both start at the gateway and skip devices that are down.

- **Down** — the device itself is offline.
- **Cut off** — the device is up, but no path of working devices reaches it.
- **Connected** — reachable from the gateway.

**Try it:**
1. Press **BFS** and **DFS** and note the reachable count.
2. Press **D** in the simulator to silence a device and wait about 15 seconds.
3. The device appears under **Failed devices**, the map turns it red, and the counts change.
4. Press **R** to bring it back.

API: `GET /api/topology/traversal?mode=bfs` (or `dfs`)

### Prim and Kruskal — power-efficient routing (Part 3)

Both build a minimum spanning tree: the cheapest set of links that still connects every reachable device to the gateway. The page shows both totals, which should always match, and compares the tree against the full mesh.

**Try it:** press **Prim** and **Kruskal**. Then silence a router with **D** and watch the tree rebuild around it.

API: `GET /api/topology/mst?algorithm=prim` (or `kruskal`)

### Route tracer (Part 3)

Tap a device under **Route tracer and history log** to highlight its path to the gateway, with hops and cost. If the device's route changes (for example after a failure), it is marked **REROUTED**.

API: `GET /api/topology/route/{mac}`

---

## 8. API Endpoints

### Part 1

| Method | Route | What it does |
|---|---|---|
| `POST` | `/api/sensors/register` | Register a sensor (MAC, location, category) |
| `GET` | `/api/sensors` | List all registered sensors |
| `POST` | `/api/telemetry/moisture` | Ingest `TelemetryPacket<float>` (Part 2: now queued) |
| `POST` | `/api/telemetry/power` | Ingest `TelemetryPacket<int>` (Part 2: now queued) |
| `POST` | `/api/telemetry/valve` | Ingest `TelemetryPacket<bool>` — valves and relays (Part 2: now queued) |
| `POST` | `/api/telemetry/batch` | Store a raw batch in the jagged arrays |
| `GET` | `/api/telemetry/batches/summary` | Transfer jagged arrays into `List<T>` and summarise |
| `POST` | `/api/deployment/validate` | Recursively validate a deployment tree |
| `POST` | `/api/sensors/{mac}/attachment` | Multipart file upload |
| `GET` | `/api/dashboard/summary` | Counts plus the 20 most recent log lines |
| `GET` | `/api/demo/operator-overloading` | Aggregate two meters using overloaded `+`, `-`, `>` |

### Part 2

| Method | Route | What it does |
|---|---|---|
| `GET` | `/api/stream/stats` | Queue sizes, critical bypasses, wait times, alert counters |
| `GET` | `/api/stream/recent?count=50` | Recently processed packets and the queue each one used |
| `GET` | `/api/devices?q=&category=&alert=&log=` | Search / filter devices (`alert` = critical, warning, offline, normal, any) |
| `GET` | `/api/devices/{mac}` | One device's live state (O(1) lookup) |
| `GET` | `/api/devices/{mac}/history?sensorType=&from=&to=&max=` | Timestamp-ordered history |
| `GET` | `/api/alerts` | Active faults, disconnected nodes, recent alert events |
| `POST` | `/api/commands` | Issue a manual override (pushed onto the undo stack) |
| `POST` | `/api/commands/undo` | Revert the most recent command |
| `GET` | `/api/commands/stack` | The undo stack, top first |
| `GET` | `/api/commands/history` | Every command issued, newest first |
| `GET` | `/api/commands/overrides` | Active overrides (polled by the devices) |
| `GET` | `/api/insights` | Ranked suggested actions |
| `GET` | `/api/insights/patterns` | The learned alert → action table |

### Part 3

| Method | Route | What it does |
|---|---|---|
| `GET` | `/api/topology` | The mesh: devices with status (Connected, Down, Cut off), links, and spanning-tree cost |
| `GET` | `/api/topology/route/{mac}` | Route from one device to the gateway, with re-route detection |
| `GET` | `/api/topology/traversal?mode=bfs` | Reachability from the gateway (`bfs` or `dfs`) |
| `GET` | `/api/topology/mst?algorithm=prim` | Minimum spanning tree (`prim` or `kruskal`) with both totals |
| `GET` | `/api/history/range?mac=&sensorType=&from=&to=&limit=` | AVL-tree range query with tree size, height and nodes visited |

---

## 9. Where Each Requirement Lives

### Part 1

| Requirement | File |
|---|---|
| **Generics** — `TelemetryPacket<T>` | `SmartX.Api/Models/TelemetryPacket.cs` |
| **Operator overloading** — `+`, `-`, `>`, `<`, `==`, `!=` | `SmartX.Api/Models/SensorReading.cs` |
| **Jagged arrays** — `float[][]`, `int[][]`, `bool[][]` | `SmartX.Api/Services/TelemetryBatchStore.cs` |
| **Recursion** — nested deployment-tree validation | `SmartX.Api/Services/DeploymentValidator.cs` |
| **Collections** — `List<T>`, `ConcurrentDictionary`, `ObservableCollection<T>` | `SmartX.Api/Models/SensorStore.cs`, MAUI pages |
| **File upload** — multipart streaming | `SmartX.Api/Program.cs`, `SmartX.Maui/Services/ApiService.cs` |
| **Engagement feature** — severity-coded live log + pulsing anomaly card | `SmartX.Maui/Pages/TelemetryDashboardPage.xaml(.cs)` |

### Part 2

| Requirement | Data structure | File |
|---|---|---|
| FIFO telemetry processing | `Queue<TelemetryEnvelope>` | `SmartX.Api/Services/TelemetryPipeline.cs` |
| Critical alerts bypass the queue | `PriorityQueue<TelemetryEnvelope, (urgency, sequence)>` | `SmartX.Api/Services/TelemetryPipeline.cs` |
| Background processing | `BackgroundService` draining both queues | `SmartX.Api/Services/TelemetryProcessor.cs` |
| Undo for manual overrides | `Stack<CommandRecord>` | `SmartX.Api/Services/CommandService.cs` |
| O(1) live device lookup by MAC | `Dictionary<string, DeviceState>` | `SmartX.Api/Services/DeviceRegistry.cs` |
| Unique faults and disconnected nodes | `HashSet<string>` ×2 | `SmartX.Api/Services/AlertTracker.cs` |
| Disconnect detection | Heartbeat watchdog | `SmartX.Api/Services/DeviceWatchdog.cs` |
| Pattern analysis + suggestions | `Dictionary<trigger, Dictionary<action, count>>`, `PriorityQueue` ranking, `HashSet` de-duplication, least-squares trend | `SmartX.Api/Services/SuggestionEngine.cs` |
| Search / filter | Category, alert-state and text filters | `DeviceRegistry.Search`, `SmartX.Maui/Pages/CommandStreamPage.xaml(.cs)` |
| Navigation that keeps state | Singleton pages, timers paused while hidden | `SmartX.Maui/MauiProgram.cs`, `AppShell.xaml` |
| Devices that hit the API | HTTP simulator with fault injection | `SmartX.Simulator/` |

### Part 3

| Requirement | Data structure / algorithm | File |
|---|---|---|
| Timestamped telemetry with range queries | AVL tree | `SmartX.Api/Structures/AvlTree.cs`, used by `SmartX.Api/Services/TelemetryHistory.cs` |
| Mesh network | Weighted graph (adjacency list) | `SmartX.Api/Structures/MeshGraph.cs` |
| Connected / down devices | BFS (`Queue`) and DFS (`Stack`) | `SmartX.Api/Structures/MeshGraph.cs` |
| Power-efficient routing to the gateway | Prim (`PriorityQueue`) and Kruskal (union-find) | `SmartX.Api/Structures/MeshGraph.cs` |
| Building the mesh, routes and MST results | — | `SmartX.Api/Services/TopologyService.cs` |
| Topology and history endpoints | — | `TopologyEndpoints.cs`, `SmartX.Api/Endpoints/HistoryEndpoints.cs` |
| Network Topology dashboard | Map, route tracing, history log | `SmartX.Maui/Pages/NetworkTopologyPage.xaml(.cs)` |
| Map and history chart drawing | `GraphicsView` + `IDrawable` | `SmartX.Maui/Charts/TopologyDrawable.cs` |
| Automated tests | xUnit | `SmartX.Tests/` |

### How the suggestion engine works

1. **Triggers.** Every *new* alert (a fault or a disconnect, never a suppressed duplicate) is a trigger, e.g. `Moisture:24:6F:28:02:00:01`.
2. **Actions.** Every command, deliberate search or device the operator opens within three minutes of a trigger is counted against it in a transition table: `trigger → (action → count)`.
3. **Confidence.** `confidence = times the action followed the trigger ÷ times the trigger happened`. An action is suggested once it has followed the trigger at least twice with at least 30 % confidence. A `HashSet` on each trigger stops one action being counted twice for the same alert.
4. **Ranking.** Learned actions, rule-based recommendations, trend predictions and watchlist items are scored, de-duplicated with a `HashSet`, and the highest scores come first out of a max-heap `PriorityQueue`.

---

## 10. Automated Tests

Stop the API first (the tests build it, and a running copy locks the file), then run:

```powershell
dotnet test SmartX.Tests
```

17 tests cover the AVL tree, the mesh graph (BFS, DFS, Prim, Kruskal), the priority queue, the alert sets and undo.

---

## 11. Troubleshooting

| Problem | Fix |
|---|---|
| The app says the API is offline, or the map is empty | Start `SmartX.Api` first, then the simulator, then the app. |
| Build fails with **MSB3027 / MSB3021** (file locked) | The API is still running. Stop it with Ctrl+C and build again. |
| No devices on the map, or devices show as **Unassigned** | The device registry is in memory. After restarting the API, restart the simulator too. |
| Port 5000 is already in use | Stop the other program or the old API window. |
| Packages will not restore | `dotnet restore` needs internet access to NuGet. |

**Known limitations:** all data is lost when the API stops (no database). The spanning tree minimises the total cost of the whole network, not the cost of each individual route. The "saves %" figure compares the current tree with the full healthy mesh.

---

## Reference List

Adelson-Velsky, G.M. and Landis, E.M., 1962. An algorithm for the organization of information. *Doklady Akademii Nauk SSSR*, 146(2), pp. 263–266.

Agrawal, R., Imielinski, T. and Swami, A., 1993. Mining association rules between sets of items in large databases. In: *Proceedings of the 1993 ACM SIGMOD International Conference on Management of Data*. New York: ACM, pp. 207–216.

Cormen, T.H., Leiserson, C.E., Rivest, R.L. and Stein, C., 2022. *Introduction to Algorithms*. 4th ed. Cambridge, MA: MIT Press.

Docker Docs, 2026. *Compose file reference*. [online] Available at: <https://docs.docker.com/compose/compose-file/> [Accessed 13 September 2026].

IIE, 2026. *PROG7312 PoE*. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. *Background tasks with hosted services in ASP.NET Core*. [online] Available at: <https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services> [Accessed 19 October 2026].

Microsoft Docs, 2026. *Call a web API from a .NET MAUI app*. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/maui/data-cloud/local-web-services> [Accessed 13 September 2026].

Microsoft Docs, 2026. *Minimal APIs overview*. [online] Available at: <https://learn.microsoft.com/en-us/aspnet/core/fundamentals/minimal-apis/overview> [Accessed 13 September 2026].

Microsoft Docs, 2026. *PriorityQueue<TElement,TPriority> class*. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.priorityqueue-2> [Accessed 19 October 2026].

Microsoft Docs, 2026. *Unit testing C# in .NET using dotnet test and xUnit*. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-csharp-with-xunit> [Accessed 13 November 2026].

Sedgewick, R. and Wayne, K., 2011. *Algorithms*. 4th ed. Boston: Addison-Wesley.