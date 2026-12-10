# Smart-X IoT Mesh Ecosystem — Complete PoE (Parts 1, 2 & 3)

A simulated, high-throughput IoT ingestion gateway, real-time command processor, and self-healing mesh routing platform for the **Smart-X ecosystem** (hydroponic farms, utility trackers, and smart grid nodes). Built on **.NET 10** with an **ASP.NET Core Minimal API** backend, a **Blazor WebAssembly** frontend, and an independent **ESP32 HTTP Fleet Simulator** (`SmartX.DeviceSim`), sharing strongly-typed domain models and custom data structures through `SmartX.Shared`.

All three architectural pillars are fully implemented and interconnected:
1. **Part 1 — Sensor Data Ingestion & Telemetry** (`/ingestion`, `/dashboard`)
2. **Part 2 — Real-Time Command Stream & History** (`/stream`)
3. **Part 3 — Network Topology & Mesh Routing** (`/topology`)

---

## Table of Contents
1. [Part 3 — Network Topology, Self-Healing Mesh Routing & AVL Historical Queries](#part-3--network-topology-self-healing-mesh-routing--avl-historical-queries)
   - [P3.1 What Was Added in Part 3](#p31-what-was-added-in-part-3)
   - [P3.2 Part 3 Data Structures & Algorithmic Complexity](#p32-part-3-data-structures--algorithmic-complexity)
   - [P3.3 Part 3 API Endpoints](#p33-part-3-api-endpoints)
   - [P3.4 How to Test Part 3 (UI & curl)](#p34-how-to-test-part-3-ui--curl)
   - [P3.5 Iterative Improvements Applied (Part 1 & Part 2 Feedback)](#p35-iterative-improvements-applied-part-1--part-2-feedback)
2. [Part 2 — Real-Time Command Stream & Device Management](#part-2--real-time-command-stream--device-management)
   - [P2.1 What Was Added in Part 2](#p21-what-was-added-in-part-2)
   - [P2.2 Where Each Part 2 Data Structure Is Used](#p22-where-each-part-2-data-structure-is-used)
   - [P2.3 How a Packet Flows](#p23-how-a-packet-flows)
   - [P2.4 Alert Rules](#p24-alert-rules)
   - [P2.5 How to Test Part 2](#p25-how-to-test-part-2)
   - [P2.6 Part 2 API Endpoints](#p26-part-2-api-endpoints)
3. [Part 1 — Core Ingestion, C# Generics & Engagement Dashboard](#part-1--core-ingestion-c-generics--engagement-dashboard)
   - [P1.1 Architecture & Data Flow](#p11-architecture--data-flow)
   - [P1.2 Advanced C# Concepts](#p12-advanced-c-concepts)
   - [P1.3 Dynamic Dashboard Engagement Feature](#p13-dynamic-dashboard-engagement-feature)
   - [P1.4 Part 1 API Endpoints](#p14-part-1-api-endpoints)
4. [Prerequisites & Setup Instructions](#prerequisites--setup-instructions)
   - [Running with Docker Compose (Recommended)](#running-with-docker-compose-recommended)
   - [Running Locally Without Docker (Three Terminals)](#running-locally-without-docker-three-terminals)
5. [Complete Solution Structure](#complete-solution-structure)
6. [Troubleshooting](#troubleshooting)
7. [References (IIE Harvard Style)](#references-iie-harvard-style)

---

## Part 3 — Network Topology, Self-Healing Mesh Routing & AVL Historical Queries

In the final phase of the Smart-X ecosystem, the platform models the physical wireless topology of dispersed ESP32 nodes operating over mesh protocols such as **Espressif ESP-NOW**, **Zigbee**, and **Thread**. Unlike standard Wi-Fi star topologies where every sensor depends on a single router link, mesh nodes forward packets across neighbouring peers so the network automatically self-heals around offline nodes while minimising RF transmission power.

### P3.1 What Was Added in Part 3

```text
src/SmartX.Shared
├── Models/TopologyModels.cs               → MeshVertex, MeshLink, MstResult, TraversalResult, NodeRouteResponse, HistoricalRangeResponse
└── Collections/
    ├── AvlTelemetryTree.cs                → Self-balancing AVL BST keyed by UTC ticks (LL, RR, LR, RL rotations)
    └── MeshNetworkGraph.cs                → Weighted undirected mesh graph, BFS, DFS, Prim's MST, Kruskal's MST, route pathfinder

src/SmartX.Api
├── Endpoints/TopologyEndpoints.cs         → All Part 3 topology, routing, outage simulation, and AVL range query routes
└── Services/
    ├── HistoricalTelemetryTreeStore.cs    → Thread-safe per-sensor AVL tree store with 6-hour historical seeding
    ├── MeshTopologyService.cs             → Builds physical mesh graph, runs MST/traversal algorithms, simulates outages
    ├── PacketProcessor.cs                 → Updated to index every incoming live stream packet into HistoricalTelemetryTreeStore
    └── PatternEngine.cs                   → Upgraded to second-order Markov sequences + outcome weighting + time decay

src/SmartX.Client
├── Layout/MainLayout.razor                → Activated "Network Topology" as a full first-class navigation pillar
├── Services/SmartXApiClient.cs            → Added async HTTP client methods for topology, routing, outage toggle, and AVL queries
└── Pages/Topology.razor                   → Interactive SVG mesh canvas, Prim/Kruskal switcher, MAC route tracer, outage toggle & AVL range table
```

### P3.2 Part 3 Data Structures & Algorithmic Complexity

| Requirement | Data Structure / Algorithm | Location | Time Complexity | Architectural Role & Efficiency Justification |
| :--- | :--- | :--- | :--- | :--- |
| **Historical Time-Range Telemetry Queries** | **Self-Balancing AVL Tree** (`AvlTelemetryTree`) | `SmartX.Shared/Collections/AvlTelemetryTree.cs` | Insert: $O(\log n)$<br>Range Query: $O(\log n + k)$ | Stores timestamped `SensorReading` entries ordered by `UtcTicks`. Enforces height balance ($\|h_L - h_R\| \le 1$) via single/double rotations so chronological inserts never degenerate into an $O(n)$ linked list. Range queries prune entire subtrees outside `[from, to]`. |
| **Physical Mesh Network Topology** | **Weighted Undirected Graph** (Adjacency Lists) | `SmartX.Shared/Collections/MeshNetworkGraph.cs` | Vertex Lookup: $O(1)$<br>Space: $O(V + E)$ | Models ESP32 nodes and the central border router as vertices (`Dictionary<string, MeshVertex>`) and wireless links as bidirectional edges weighted by RF transmission power cost ($\text{mW}$) and RSSI ($\text{dBm}$). |
| **Subnet & Gateway Reachability** | **Breadth-First Search (BFS)** & **Depth-First Search (DFS)** | `MeshNetworkGraph.TraverseBfs`<br>`MeshNetworkGraph.TraverseDfs` | $O(V + E)$ | **BFS** (FIFO `Queue<T>`) discovers shortest-hop paths from the central gateway and flags unreachable/offline nodes. **DFS** inspects deep subnet branches to diagnose zone partitions. |
| **Power-Optimal Mesh Routing Backbone** | **Prim's MST** (Min-Heap) & **Kruskal's MST** (Union-Find) | `MeshNetworkGraph.ComputePrimMst`<br>`MeshNetworkGraph.ComputeKruskalMst` | Prim: $O(E \log V)$<br>Kruskal: $O(E \log E)$ | Eliminates redundant broadcast loops while connecting all active nodes with minimum cumulative RF power ($\sum \text{mW}$). Recomputes dynamically when a node drops offline to provide self-healing multi-hop failover. |

### P3.3 Part 3 API Endpoints

| Method | Route | Purpose |
| :--- | :--- | :--- |
| `GET` | `/api/topology` | Returns full mesh snapshot: vertices, all RF links, Prim's MST, Kruskal's MST, BFS & DFS traversals |
| `GET` | `/api/topology/route/{mac}` | Traces the active multi-hop route from a specific sensor MAC address back to the central gateway |
| `GET` | `/api/topology/traversal?algorithm=BFS&rootMac=` | Executes `BFS` or `DFS` from a given root MAC and returns visit order, hop depths, and offline nodes |
| `POST` | `/api/topology/nodes/{mac}/toggle-outage` | Simulates a hardware/power failure on a mesh node and recalculates self-healing MST routes |
| `POST` | `/api/topology/reset-outages` | Restores all simulated offline mesh nodes and heals the primary lowest-power MST backbone |
| `GET` | `/api/telemetry/{sensorId}/range?from=&to=` | Executes an $O(\log n + k)$ AVL Tree range query and returns matched readings plus tree height & rotation stats |

### P3.4 How to Test Part 3 (UI & curl)

#### 1. Interactive SVG Mesh Topology & Self-Healing Failover
1. Open the client at `http://localhost:8080/topology` (or click **Network Topology** in the top bar).
2. Select **Node 05 · Pump Relay (`AA:BB:CC:00:00:05`)** in the **MAC Route Tracker** and click **Trace Route**.
   * *Normal state:* Routes via `AA:BB:CC:00:00:05 ──▶ AA:BB:CC:00:00:01 ──▶ AA:BB:CC:00:00:00` (2 hops, $21.90\text{ mW}$).
3. Select **Node 01 · Moisture A (`AA:BB:CC:00:00:01`)** and click **Simulate Outage / Restore**.
   * *Self-healed state:* Node 01 turns red (`[OFFLINE]`), the MST backbone automatically reroutes through **Node 02 (`AA:BB:CC:00:00:02`)**, and tracing Node 05 now resolves via `AA:BB:CC:00:00:05 ──▶ AA:BB:CC:00:00:02 ──▶ AA:BB:CC:00:00:00` ($39.50\text{ mW}$).

Via `curl`:
```bash
# 1. Inspect the initial Prim and Kruskal MSTs
curl -s http://localhost:5080/api/topology | jq '{primPower: .primMst.totalPowerCostMw, kruskalPower: .kruskalMst.totalPowerCostMw}'

# 2. Simulate an outage on Node 01 (AA:BB:CC:00:00:01)
curl -s -X POST http://localhost:5080/api/topology/nodes/AA:BB:CC:00:00:01/toggle-outage

# 3. Verify Node 05 self-heals via Node 02
curl -s http://localhost:5080/api/topology/route/AA:BB:CC:00:00:05

# 4. Restore all nodes
curl -s -X POST http://localhost:5080/api/topology/reset-outages
```

#### 2. AVL Tree Historical Range Query
1. On `/topology`, scroll to **Historical Telemetry Range Query (AVL Self-Balancing Tree)**, choose a sensor and time window, and click **Query AVL Tree**.
2. Observe the balanced tree height (e.g., `Height = 9` for `360+` seeded nodes, satisfying $h \le 1.44 \log_2(360) \approx 12.2$) and total AVL rotations performed.

Via `curl`:
```bash
# Fetch a sensor ID first
SENSOR_ID=$(curl -s http://localhost:5080/api/sensors | jq -r '.[0].id')

# Query the last 2 hours from the self-balancing AVL Tree
FROM=$(date -u -d "2 hours ago" +"%Y-%m-%dT%H:%M:%SZ")
TO=$(date -u +"%Y-%m-%dT%H:%M:%SZ")
curl -s "http://localhost:5080/api/telemetry/${SENSOR_ID}/range?from=${FROM}&to=${TO}"
```

### P3.5 Iterative Improvements Applied (Part 1 & Part 2 Feedback)

* **Part 2 Feedback Refinement (Closing the 5% Historical Reasoning Deduction):** `PatternEngine.cs` was upgraded from a basic first-order transition counter (`alert → action`) to a **hybrid first- and second-order Markov sequence model** (`seq:alert>>search → command`) incorporating **exponential recency decay** ($t_{1/2} = 30\text{ min}$) and **outcome-validated confidence boosting** (`RecordAlertResolved()`), prioritising actions that historically cured faults over unverified operator clicks.
* **Part 1 Feedback Refinement:** `FileClassifier.cs` enforces an extension allowlist (`config`, `log`, `photo`), a `15 MB` file ceiling, and AES-256 round-trip decryption on `GET /api/sensors/{id}/attachments/{attId}/download`.

---

## Part 2 — Real-Time Command Stream & Device Management

In Part 2 the gateway transitions from batch ingestion to a real-time event-driven processing engine: devices POST telemetry over HTTP, packets are queued into dual lanes, critical alerts preempt standard traffic, operators issue manual override commands with LIFO undo, and a predictive engine forecasts threshold breaches.

### P2.1 What Was Added in Part 2

```text
src/SmartX.DeviceSim   → Console app: simulated ESP32 fleet posting live HTTP telemetry
src/SmartX.Api
├── Endpoints/StreamEndpoints.cs      → All Part 2 stream, device, alert, command, and insight routes
└── Services/
    ├── TelemetryPipeline.cs          → Dual-lane ingestion: standard Queue<T> + priority BinaryHeapPriorityQueue<T>
    ├── PipelineWorker.cs             → BackgroundService draining priority lane before standard FIFO lane
    ├── PacketProcessor.cs            → Updates DeviceRegistry, TelemetryStore, TimelineStore, AVL Tree & AlertTracker
    ├── DeviceRegistry.cs             → Dictionary<MAC, DeviceState> for O(1) device state tracking
    ├── TimelineStore.cs              → SortedDictionary<DateTimeOffset, double> per sensor
    ├── AlertTracker.cs               → HashSet<string> deduplicating active faults
    ├── DisconnectMonitor.cs          → Background monitor raising critical alerts when nodes go silent (>12 s)
    ├── CommandService.cs             → Stack<DeviceCommand> LIFO undo history for manual overrides
    ├── PatternEngine.cs              → First- & second-order sequence transition learner
    ├── TrendPredictor.cs             → Ordinary least-squares linear regression forecasting threshold breaches
    └── InsightsService.cs            → Ranks contextual operator recommendations via min-heap
src/SmartX.Shared/Collections/BinaryHeapPriorityQueue.cs → Custom binary min-heap priority queue
src/SmartX.Client
├── Pages/CommandStream.razor         → Real-time command stream & telemetry console
├── Components/                       → InsightsPanel, CommandConsole, PipelineMonitor, TimelineChart
└── Services/SessionState.cs          → Preserves UI filters and cached snapshots across navigation
```

### P2.2 Where Each Part 2 Data Structure Is Used

| Requirement | Structure | File | Why It Fits |
| :--- | :--- | :--- | :--- |
| **FIFO message queue** | `Queue<QueuedPacket>` | `TelemetryPipeline.cs` | Normal telemetry is handled strictly in arrival order ($O(1)$ enqueue/dequeue). |
| **Priority queue** | Custom `BinaryHeapPriorityQueue<T>` | `Shared/Collections/` | Critical alerts always preempt standard packets in $O(\log n)$ time. |
| **Undo history** | `Stack<DeviceCommand>` | `CommandService.cs` | Most recent manual override is reverted first (LIFO). |
| **Live devices** | `Dictionary<string, DeviceState>` | `DeviceRegistry.cs` | Case-insensitive $O(1)$ lookup by MAC address for every packet. |
| **Sensor timeline** | `SortedDictionary<DateTimeOffset, double>` | `TimelineStore.cs` | Out-of-order / late packets slot cleanly into chronological order. |
| **Unique active faults** | `HashSet<string>` (`MAC\|kind`) | `AlertTracker.cs` | `Add()` returns `false` on duplicates, preventing alert storms. |
| **Pattern analysis** | `Dictionary<string, Dictionary<string, TransitionStat>>` | `PatternEngine.cs` | Tracks multi-step operator workflows and fault-resolution rates. |
| **Suggestion ranking** | `BinaryHeapPriorityQueue<Suggestion>` | `InsightsService.cs` | Surfaces highest-urgency predictive and learned suggestions first. |

### P2.3 How a Packet Flows

```text
Device (SmartX.DeviceSim or curl)
   │  POST /api/stream/packets      ← O(1) Dictionary lookup: is this MAC registered?
   ▼
Critical? (AlertRules)
   ├── no  ─▶ Queue<T>                      (Standard FIFO lane)
   └── yes ─▶ BinaryHeapPriorityQueue<T>    (Priority lane, always served first)
                     │
                     ▼
        PipelineWorker (BackgroundService) → PacketProcessor
          1. Update DeviceRegistry (Dictionary)
          2. Feed Part 1 TelemetryStore (RollingWindow + z-score)
          3. Add to TimelineStore (SortedDictionary) & HistoricalTelemetryTreeStore (AVL Tree)
          4. Evaluate threshold/anomaly rules → AlertTracker (HashSet deduplication)
          5. PatternEngine learns from new or resolved alerts
```

### P2.4 Alert Rules

| Device Type | Critical (Priority Lane) | Warning |
| :--- | :--- | :--- |
| **Environmental (Moisture)** | Below `20 %` | Outside `0–100 %` |
| **Power Consumption** | Above `800 W` | Negative reading (`< 0 W`) |
| **Actuator** | — | Value other than `0` or `1` |
| **Any Node** | No packet for `12 s` → `"Disconnected"` | Rolling z-score anomaly (Part 1) |

### P2.5 How to Test Part 2

* **Priority Queue Bypass:**
  ```bash
  curl -X POST "http://localhost:5080/api/stream/test/burst?count=300"
  curl http://localhost:5080/api/stream/stats
  ```
  In `recentPriority`, the critical packet exhibits a high `enqueueSeq` (e.g., `302`) alongside a low `processSeq` (e.g., `2`), proving it jumped ahead of the 300 queued FIFO packets.
* **LIFO Undo Stack:**
  ```bash
  curl -X POST http://localhost:5080/api/commands -H "Content-Type: application/json" \
    -d '{"type":"PumpOn","macAddress":"AA:BB:CC:00:00:05"}'
  curl -X POST http://localhost:5080/api/commands/undo
  ```

### P2.6 Part 2 API Endpoints

| Method | Route | Purpose |
| :--- | :--- | :--- |
| `POST` | `/api/stream/packets` | Ingest device telemetry (`202 Accepted` + assigned lane) |
| `POST` | `/api/stream/test/burst?count=N` | Enqueues `N` normal packets followed by `1` critical packet |
| `GET` | `/api/stream/stats` | Queue depths, counters, recent and priority packets |
| `GET` | `/api/stream/snapshot` | Aggregated dashboard snapshot (`q`, `category`, `alertState`) |
| `GET` | `/api/stream/timeline/{sensorId}` | Chronological readings from `SortedDictionary` |
| `GET` | `/api/devices` | Search and filter registered devices |
| `GET` | `/api/devices/{mac}/state` | Actuator state polled by `SmartX.DeviceSim` |
| `GET` | `/api/alerts` | Active (`HashSet`) and historical alerts |
| `POST` | `/api/commands` | Issue manual override command |
| `POST` | `/api/commands/undo` | Pop `Stack<DeviceCommand>` and revert state |
| `GET` | `/api/commands` | View undo stack (top-first) and audit log |
| `GET` | `/api/insights` | Ranked predictive and learned operator suggestions |
| `GET` | `/api/sensors/{id}/attachments/{attId}/download` | Download AES-256 decrypted sensor attachment |

---

## Part 1 — Core Ingestion, C# Generics & Engagement Dashboard

### P1.1 Architecture & Data Flow

`SmartX.Shared` is referenced by `SmartX.Api`, `SmartX.Client`, and `SmartX.DeviceSim` so wire DTOs (`SensorProfile`, `TelemetryPacket<T>`, `SensorReading`, `MeshVertex`) exist in a single strongly-typed assembly with zero model drift.

```text
ESP32 (simulated) ─▶ TelemetrySimulator / PacketProcessor
                          │
                          ▼
                 TelemetryStore.IngestBatch()
                 ┌──────────────────────────────────────────┐
                 │ 1. double[][] jagged array               │ ← raw ragged historical batches
                 │ 2. RollingWindow<T> (List<T>-backed)     │ ← fixed-capacity bounded window
                 │    + AvlTelemetryTree (UtcTicks-indexed) │ ← O(log n + k) range queries
                 └──────────────────────────────────────────┘
                          │
                          ▼
              Minimal API endpoints (async, JSON)
                          │
                          ▼
          Blazor WASM Dashboard (non-blocking async UI)
```

### P1.2 Advanced C# Concepts

| Requirement | Location | Implementation Notes |
| :--- | :--- | :--- |
| **Generics** | `SmartX.Shared/Models/TelemetryPacket.cs` | `TelemetryPacket<T>` carries `float`, `int`, or `bool` payloads without boxing to `object`. |
| **Operator Overloading** | `SmartX.Shared/Models/SensorReading.cs` | Overloads `+`, `-`, `*`, `>`, `<`, `>=`, `<=`, `==`, `!=` for cross-sensor aggregation (`/api/telemetry/aggregate`). |
| **Jagged Arrays → `List<T>`** | `SmartX.Api/Services/TelemetryStore.cs` | Ragged `double[][]` batches flatten into bounded `List<T>` windows. |
| **Custom Collection** | `SmartX.Shared/Collections/RollingWindow.cs` | Fixed-capacity auto-evicting sliding window for sparklines and z-score anomaly detection. |
| **Recursion** | `SmartX.Api/Services/RecursiveDeploymentValidator.cs` | Recursively validates nested `DeploymentNode` hierarchies (`Facility → Zone → Sub-Zone → Device`) with explicit base cases and max-depth protection. |
| **`List<T>` Issue Tracking** | `SmartX.Api/Services/TelemetryStore.cs` | Backs the collaborative "Crew Log" feed (`POST /api/issues`, `GET /api/issues`). |

### P1.3 Dynamic Dashboard Engagement Feature

The Engagement Dashboard (`/dashboard`) implements gamified telemetry feedback (Alam and Gleason, 2023; Burnay, Bouraga and Lega, 2023):
* **Signal Health Ring:** Dynamic SVG ring reflecting the live proportion of anomaly-free sensors.
* **Clean Streak & Badge Tiers (`Unranked → Bronze → Silver → Gold`):** Consecutive anomaly-free polling cycles build operator streaks.
* **Pulsing Anomaly Cards:** Cards shift to high-contrast crimson alerts when rolling z-scores breach statistical thresholds.
* **Crew Log:** Shared troubleshooting activity log linked directly to sensor IDs.

### P1.4 Part 1 API Endpoints

| Method | Route | Purpose |
| :--- | :--- | :--- |
| `GET` | `/api/health` | API liveness check |
| `POST` / `GET` | `/api/sensors` | Register or list sensor profiles |
| `POST` | `/api/sensors/{id}/upload` | Upload & AES-256 encrypt sensor config/log/photo |
| `POST` | `/api/telemetry/float` \| `/int` \| `/bool` | Generic typed telemetry ingestion |
| `POST` | `/api/telemetry/batch` | Ragged batch ingestion into jagged array + rolling window |
| `GET` | `/api/telemetry/{sensorId}/history` | Rolling history + z-score statistics |
| `GET` | `/api/telemetry/aggregate` | Operator-overloaded cross-sensor comparison |
| `POST` | `/api/deployment/validate` | Recursive deployment tree validation |
| `POST` / `GET` | `/api/issues` | Crew Log issue reporting |
| `GET` | `/api/engagement/summary` | Health percentage, clean streak, and badge tier |

---

## Prerequisites & Setup Instructions

* **.NET 10 SDK** (`dotnet --version` $\rightarrow$ `10.0.x`)
* **Docker Desktop** (optional, recommended for single-command multi-container orchestration)
* **Modern Web Browser** with WebAssembly support (Chrome, Edge, Firefox, Safari)

### Running with Docker Compose (Recommended)

From the root directory containing `docker-compose.yml`:

```bash
docker compose up --build
```

* **Blazor WebAssembly Frontend:** `http://localhost:8080`
* **ASP.NET Core Minimal API:** `http://localhost:5080`
* **ESP32 Fleet Simulator (`smartx-devicesim`):** Starts automatically and streams live HTTP packets to the API.

### Running Locally Without Docker (Three Terminals)

Open three terminals rooted at the repository folder (`prog7312-g1-2026-prog7312-poe-st10266958`):

**Terminal 1 — Start the Minimal API Backend**
```bash
cd src/SmartX.Api
dotnet restore
dotnet build
dotnet run
```
*(Listens on `http://localhost:5080`)*

**Terminal 2 — Start the Simulated ESP32 Fleet**
```bash
cd src/SmartX.DeviceSim
dotnet restore
dotnet run
```
*(Streams live telemetry to `http://localhost:5080/api/stream/packets`)*

**Terminal 3 — Start the Blazor WebAssembly Client**
```bash
cd src/SmartX.Client
dotnet restore
dotnet run
```
*(Open the local URL printed in the terminal, typically `http://localhost:5100` or `http://localhost:5000`)*

---

## Complete Solution Structure

```text
prog7312-g1-2026-prog7312-poe-st10266958/
├── SmartX.sln
├── docker-compose.yml
├── README.md
├── FEEDBACK_UPDATES.md
├── scripts/
│   ├── test-part2.sh
│   └── Test-Part2.ps1
└── src/
    ├── SmartX.Shared/
    │   ├── Collections/
    │   │   ├── AvlTelemetryTree.cs          # Part 3: Self-balancing AVL tree (O(log n + k) range queries)
    │   │   ├── BinaryHeapPriorityQueue.cs   # Part 2 & 3: Custom min-heap for alerts & Prim's MST
    │   │   ├── MeshNetworkGraph.cs          # Part 3: Weighted graph, BFS, DFS, Prim's & Kruskal's MST
    │   │   └── RollingWindow.cs             # Part 1: Bounded sliding window collection
    │   └── Models/
    │       ├── DeploymentNode.cs
    │       ├── Dtos.cs
    │       ├── SensorProfile.cs
    │       ├── SensorReading.cs
    │       ├── StreamModels.cs
    │       ├── TelemetryPacket.cs
    │       └── TopologyModels.cs            # Part 3: Mesh, MST, Traversal & AVL Range DTOs
    ├── SmartX.Api/
    │   ├── Endpoints/
    │   │   ├── StreamEndpoints.cs
    │   │   └── TopologyEndpoints.cs         # Part 3: Topology, routing, outage & AVL endpoints
    │   ├── Services/
    │   │   ├── AlertRules.cs
    │   │   ├── AlertTracker.cs
    │   │   ├── CommandService.cs
    │   │   ├── DeviceRegistry.cs
    │   │   ├── DisconnectMonitor.cs
    │   │   ├── EngagementService.cs
    │   │   ├── FileClassifier.cs
    │   │   ├── FileEncryptionService.cs
    │   │   ├── HistoricalTelemetryTreeStore.cs # Part 3: Per-sensor AVL tree store
    │   │   ├── InsightsService.cs
    │   │   ├── MeshTopologyService.cs       # Part 3: Mesh topology & self-healing outage engine
    │   │   ├── PacketProcessor.cs
    │   │   ├── PatternEngine.cs             # Upgraded: 2nd-order sequence + outcome-weighted transitions
    │   │   ├── PipelineWorker.cs
    │   │   ├── RecursiveDeploymentValidator.cs
    │   │   ├── SensorRegistry.cs
    │   │   ├── StreamSnapshotBuilder.cs
    │   │   ├── TelemetryPipeline.cs
    │   │   ├── TelemetrySimulator.cs
    │   │   ├── TelemetryStore.cs
    │   │   ├── TimelineStore.cs
    │   │   └── TrendPredictor.cs
    │   ├── Program.cs
    │   └── Dockerfile
    ├── SmartX.Client/
    │   ├── Components/
    │   │   ├── CommandConsole.razor
    │   │   ├── InsightsPanel.razor
    │   │   ├── PipelineMonitor.razor
    │   │   └── TimelineChart.razor
    │   ├── Layout/
    │   │   └── MainLayout.razor
    │   ├── Pages/
    │   │   ├── Home.razor
    │   │   ├── Ingestion.razor
    │   │   ├── Dashboard.razor
    │   │   ├── CommandStream.razor
    │   │   └── Topology.razor               # Part 3: Interactive Mesh Graph, MST, Route Tracer & AVL UI
    │   ├── Services/
    │   │   ├── SessionState.cs
    │   │   └── SmartXApiClient.cs
    │   └── Dockerfile
    └── SmartX.DeviceSim/
        ├── Program.cs
        └── Dockerfile
```

---

## Troubleshooting

* **`dotnet: command not found`:** Ensure the **.NET 10 SDK** is installed (`dotnet --info`) and restart your terminal/IDE after installation.
* **CORS errors in browser console:** If `dotnet run` assigns a non-standard port to `SmartX.Client`, add that origin to `SmartX:AllowedClientOrigins` in `src/SmartX.Api/appsettings.json` and restart `SmartX.Api`.
* **Port `5080` or `8080` already in use:** Stop any conflicting background `dotnet` or Docker processes (`docker compose down`), or adjust ports in `src/SmartX.Api/Properties/launchSettings.json` and `docker-compose.yml`.
* **No live packets appearing in Command Stream or Topology:** Confirm `SmartX.DeviceSim` is running in Terminal 2 (or via `docker compose up`) and pointing to `http://localhost:5080`.

---

## References (IIE Harvard Style)

### Algorithms, Data Structures & Graph Theory
1. Adelson-Velsky, G.M. and Landis, E.M. (1962) 'An algorithm for the organization of information', *Soviet Mathematics Doklady*, 3, pp. 1259–1263.
2. Cormen, T.H., Leiserson, C.E., Rivest, R.L. and Stein, C. (2022) *Introduction to Algorithms*. 4th edn. Cambridge, MA: MIT Press.
3. Dijkstra, E.W. (1959) 'A note on two problems in connexion with graphs', *Numerische Mathematik*, 1(1), pp. 269–271. Available at: https://doi.org/10.1007/BF01386390 (Accessed: 11 November 2026).
4. Goodrich, M.T., Tamassia, R. and Goldwasser, M.H. (2014) *Data Structures and Algorithms in Java*. 6th edn. Hoboken, NJ: John Wiley & Sons.
5. Kleinberg, J. and Tardos, É. (2013) *Algorithm Design*. Harlow: Pearson Education.
6. Kruskal, J.B. (1956) 'On the shortest spanning subtree of a graph and the traveling salesman problem', *Proceedings of the American Mathematical Society*, 7(1), pp. 48–50. Available at: https://doi.org/10.2307/2033241 (Accessed: 11 November 2026).
7. Microsoft (2026) *Collections and data structures in .NET*. Available at: https://learn.microsoft.com/en-us/dotnet/standard/collections/ (Accessed: 11 November 2026).
8. Microsoft (2026) *Commonly used collection types*. Available at: https://learn.microsoft.com/en-us/dotnet/standard/collections/commonly-used-collection-types (Accessed: 11 November 2026).
9. Microsoft (2026) *PriorityQueue<TElement,TPriority> Class*. Available at: https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.priorityqueue-2 (Accessed: 11 November 2026).
10. Prim, R.C. (1957) 'Shortest connection networks and some generalizations', *Bell System Technical Journal*, 36(6), pp. 1389–1401. Available at: https://doi.org/10.1002/j.1538-7305.1957.tb01515.x (Accessed: 11 November 2026).
11. Sedgewick, R. and Wayne, K. (2011) *Algorithms*. 4th edn. Boston, MA: Addison-Wesley Professional.
12. Tarjan, R.E. (1975) 'Efficiency of a good but not linear set union algorithm', *Journal of the ACM*, 22(2), pp. 215–225. Available at: https://doi.org/10.1145/321879.321884 (Accessed: 11 November 2026).

### Wireless Mesh Networking, IoT Protocols & Edge Telemetry
13. Akyildiz, I.F., Wang, X. and Wang, W. (2005) 'Wireless mesh networks: a survey', *Computer Networks*, 47(4), pp. 445–487. Available at: https://doi.org/10.1016/j.comnet.2004.12.001 (Accessed: 11 November 2026).
14. Ali, A., Montanaro, T., Sergi, I., Carrisi, S., Galli, D., Distante, C. and Patrono, L. (2025) 'An innovative IoT and edge intelligence framework for monitoring elderly people using anomaly detection on data from non-wearable sensors', *Sensors*, 25(6), article 1735. Available at: https://doi.org/10.3390/s25061735 (Accessed: 11 November 2026).
15. Anand, S., Kandregula, L., Szydlo, T., Ranjan, R. and Jha, D.N. (2025) 'A hybrid monitoring framework for anomaly detection in smart home IoT devices', in *Proceedings of the 18th IEEE/ACM International Conference on Utility and Cloud Computing (UCC '25)*. New York: ACM. Available at: https://doi.org/10.1145/3773274.3774927 (Accessed: 11 November 2026).
16. Connectivity Standards Alliance (CSA) (2024) *Zigbee Specification Overview*. Available at: https://csa-iot.org/all-solutions/zigbee/ (Accessed: 11 November 2026).
17. Espressif Systems (2025) *ESP-NOW Wireless Communication Protocol User Guide*. Available at: https://docs.espressif.com/projects/esp-idf/en/latest/esp32/api-reference/network/esp_now.html (Accessed: 11 November 2026).
18. Fielding, R., Nottingham, M. and Reschke, J. (2022) *HTTP Semantics (RFC 9110)*. Internet Engineering Task Force. Available at: https://www.rfc-editor.org/rfc/rfc9110 (Accessed: 11 November 2026).
19. Home Assistant (2026) *Home Assistant Architecture & MQTT Integration Documentation*. Available at: https://www.home-assistant.io/integrations/mqtt/ (Accessed: 11 November 2026).
20. Institute of Electrical and Electronics Engineers (IEEE) (2020) *IEEE Standard for Low-Rate Wireless Networks (IEEE Std 802.15.4-2020)*. New York: IEEE.
21. National Institute of Standards and Technology (NIST) (2016) *Networks of 'Things' (NIST Special Publication 800-183)*. Available at: https://doi.org/10.6028/NIST.SP.800-183 (Accessed: 11 November 2026).
22. OASIS (2019) *MQTT Version 5.0 OASIS Standard*. Available at: https://docs.oasis-open.org/mqtt/mqtt/v5.0/mqtt-v5.0.html (Accessed: 11 November 2026).
23. Thread Group (2024) *Thread 1.4 Specification White Paper: IPv6-Based Low-Power Wireless Mesh Networking*. Available at: https://www.threadgroup.org/support#Whitepapers (Accessed: 11 November 2026).
24. Wu, H., O'Connor, N.E., Bruton, J., Hall, A. and Liu, M. (2022) 'Real-time anomaly detection for an ADMM-based optimal transmission frequency management system for IoT devices', *Sensors*, 22(16), article 5945. Available at: https://doi.org/10.3390/s22165945 (Accessed: 11 November 2026).

### .NET 10, ASP.NET Core Minimal APIs & Blazor WebAssembly
25. Albahari, J. (2024) *C# 12 in a Nutshell: The Definitive Reference*. Sebastopol, CA: O'Reilly Media.
26. Fielding, R.T. (2000) *Architectural Styles and the Design of Network-based Software Architectures*. Doctoral dissertation. University of California, Irvine. Available at: https://www.ics.uci.edu/~fielding/pubs/dissertation/top.htm (Accessed: 11 November 2026).
27. Lock, A. (2023) *ASP.NET Core in Action*. 3rd edn. Shelter Island, NY: Manning Publications.
28. Microsoft (2026) *ASP.NET Core Blazor WebAssembly Documentation*. Available at: https://learn.microsoft.com/en-us/aspnet/core/blazor/ (Accessed: 11 November 2026).
29. Microsoft (2026) *ASP.NET Core Minimal APIs Quick Reference*. Available at: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/minimal-apis (Accessed: 11 November 2026).
30. Microsoft (2026) *BackgroundService Class & Hosted Services in ASP.NET Core*. Available at: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services (Accessed: 11 November 2026).
31. Microsoft (2026) *Dependency Injection in .NET*. Available at: https://learn.microsoft.com/en-us/dotnet/core/extensions/dependency-injection (Accessed: 11 November 2026).
32. Microsoft (2026) *Overview of ASP.NET Core SignalR*. Available at: https://learn.microsoft.com/en-us/aspnet/core/signalr/introduction (Accessed: 11 November 2026).
33. Microsoft (2026) *System.Text.Json Serialization Overview*. Available at: https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/overview (Accessed: 11 November 2026).
34. Mozilla (2026) *Scalable Vector Graphics (SVG) Documentation*. Available at: https://developer.mozilla.org/en-US/docs/Web/SVG (Accessed: 11 November 2026).

### Security, Cryptography & Time-Series Analytics
35. Hyndman, R.J. and Athanasopoulos, G. (2021) *Forecasting: Principles and Practice*. 3rd edn. Melbourne: OTexts. Available at: https://otexts.com/fpp3/ (Accessed: 11 November 2026).
36. James, G., Witten, D., Hastie, T., Tibshirani, R. and Taylor, J. (2023) *An Introduction to Statistical Learning*. 2nd edn. Cham: Springer.
37. Microsoft (2026) *Aes Class (System.Security.Cryptography)*. Available at: https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.aes (Accessed: 11 November 2026).
38. Montgomery, D.C., Jennings, C.L. and Kulahci, M. (2015) *Introduction to Time Series Analysis and Forecasting*. 2nd edn. Hoboken, NJ: John Wiley & Sons.
39. National Institute of Standards and Technology (NIST) (2001) *Advanced Encryption Standard (AES) (FIPS PUB 197)*. Available at: https://doi.org/10.6028/NIST.FIPS.197 (Accessed: 11 November 2026).
40. National Institute of Standards and Technology (NIST) (2020) *IoT Device Cybersecurity Capability Core Baseline (NISTIR 8259A)*. Available at: https://doi.org/10.6028/NIST.IR.8259A (Accessed: 11 November 2026).
41. OWASP Foundation (2026) *Cryptographic Storage Cheat Sheet*. Available at: https://cheatsheetseries.owasp.org/cheatsheets/Cryptographic_Storage_Cheat_Sheet.html (Accessed: 11 November 2026).
42. OWASP Foundation (2026) *File Upload Cheat Sheet*. Available at: https://cheatsheetseries.owasp.org/cheatsheets/File_Upload_Cheat_Sheet.html (Accessed: 11 November 2026).
43. Rescorla, E. (2018) *The Transport Layer Security (TLS) Protocol Version 1.3 (RFC 8446)*. Internet Engineering Task Force. Available at: https://www.rfc-editor.org/rfc/rfc8446 (Accessed: 11 November 2026).
44. Timescale (2025) *TimescaleDB Hypertables and Time-Series Indexing Architecture*. Available at: https://docs.timescale.com/use-timescale/latest/hypertables/ (Accessed: 11 November 2026).

### Dashboard UX, Gamification & DevOps Tooling
45. Alam, S. and Gleason, J. (2023) 'Investigating the impact of a gamified learning analytics dashboard: Student experiences and academic achievement', *Journal of Computer Assisted Learning*, 39(6), pp. 1793–1808. Available at: https://doi.org/10.1111/jcal.12853 (Accessed: 11 November 2026).
46. Burnay, C., Bouraga, S. and Lega, M. (2023) 'When dashboard's content becomes a barrier: exploring the effects of cognitive overloads on BI adoption', in Nurcan, S., Opdahl, A.L., Mouratidis, H. and Tsohou, A. (eds) *Research Challenges in Information Science*. Cham: Springer, pp. 695–704.
47. Docker (2026) *Docker Compose Documentation*. Available at: https://docs.docker.com/compose/ (Accessed: 11 November 2026).
48. GitHub (2026) *GitHub Actions CI/CD Documentation*. Available at: https://docs.github.com/en/actions (Accessed: 11 November 2026).