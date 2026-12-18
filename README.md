# ZoneGuard — Real-Time Zone-Breach & Safety Detector

**By Mbatha's TechSolutions (Nkosingiphile Mthabela)**

[![CI](https://github.com/Nkosingiphile-tech/ZoneGuard/actions/workflows/ci.yml/badge.svg)](https://github.com/Nkosingiphile-tech/ZoneGuard/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C%23-14-239120?logo=csharp&logoColor=white)
![ONNX Runtime](https://img.shields.io/badge/ONNX%20Runtime-YOLO26n-005CED?logo=onnx&logoColor=white)
![OpenCV](https://img.shields.io/badge/OpenCvSharp-4.x-5C3EE8?logo=opencv&logoColor=white)
![SignalR](https://img.shields.io/badge/Real--Time-SignalR-0EA5E9)
![SQL Server](https://img.shields.io/badge/Database-SQL%20Server-CC2927)

**ZoneGuard** is a real-time computer vision perimeter security and workplace safety platform built with **.NET 10**, **ONNX Runtime**, **OpenCvSharp**, **SignalR**, and **SQL Server**. It transforms standard webcams, RTSP CCTV feeds, or recorded video into automated safety monitors that detect people and vehicles, maintain persistent tracking identities across frames, enforce operator-drawn polygon danger zones and tripwires, and stream cropped breach evidence to a live browser command console.

<!-- Replace with a screenshot or 15-second screen recording once captured -->
[ZoneGuard Command Console](docs/demo.png)

---

## Why ZoneGuard?

Traditional security cameras rely on pixel-level motion detection, which triggers constant false alarms from shadows, wind, rain, or passing headlights—causing operators to ignore or mute alerts. At the same time, human guards monitoring dozens of feeds suffer rapid screen fatigue.

**ZoneGuard** solves this by combining semantic object detection, cross-frame identity tracking, and ground-plane spatial geometry:

* **Class-Aware Filtering:** Alerts only on selected target classes (`person`, `car`, `truck`, `bus`, `motorcycle`, `bicycle`), ignoring environmental noise.
* **Ground-Plane Accuracy:** Evaluates where a subject's feet or tires actually touch the floor rather than testing full bounding boxes, preventing tall silhouettes from falsely tripping distant zones.
* **Dwell-Time & Cooldown Enforcement:** Requires sustained presence inside a restricted polygon (e.g., $\ge 1.5\text{ s}$) before firing an alarm, and deduplicates repeat alerts per tracked ID.
* **Instant Visual Verification:** Automatically crops the offending subject from the frame, persists the incident to SQL Server, and pushes it to the live Security Operations Console over SignalR.

---

## Key Features

### Vision & Inference Engine
* **Native C# ONNX Inference:** Runs Ultralytics **YOLO26n** directly inside `.NET 10` via `Microsoft.ML.OnnxRuntime` with no Python runtime service or HTTP/gRPC serialization overhead per frame.
* **NMS-Free Detection Head:** Uses YOLO26's end-to-end one-to-one head (`nms=False` export, `[1, N, 6]` output tensor), eliminating post-processing Non-Maximum Suppression bottlenecks.
* **Flexible Video Inputs:** Supports local webcams (`"0"`), IP/CCTV `rtsp://` streams, and auto-looping local `.mp4` footage for demos and offline testing.

### Spatial Math & Tracking (`ZoneGuard.Core`)
* **Ray-Casting Point-in-Polygon:** Supports both convex and concave (e.g., L-shaped) custom danger zones.
* **Directional Tripwire Geometry:** Detects segment intersections between an object's frame-to-frame movement vector and operator-drawn tripwire lines.
* **Persistent IoU Multi-Object Tracker:** Assigns stable `#TrackId` labels across frames with a missed-frame grace period to survive temporary detector flicker.
* **Resolution-Independent Zones:** Stores zone vertices in normalized `[0.0, 1.0]` coordinates so saved zones scale accurately across 480p webcams, 1080p clips, and 4K RTSP feeds.

### Security Operations Console (`wwwroot/index.html`)
* **Interactive Canvas Zone Designer:** Click directly on the live MJPEG video feed with a live rubber-band preview line, vertex numbering, undo/clear controls, and per-zone target class toggles.
* **Real-Time KPI Telemetry:** Live SignalR updates for inference FPS, active tracked objects, armed zone counts, and unacknowledged breach alerts.
* **Breach Evidence Feed & Lightbox:** Filter alerts (`All`, `Unread`, `Polygons`, `Tripwires`), inspect cropped snapshots and spatial metadata in a modal viewer, acknowledge incidents (individually or in bulk), and toggle Web Audio alert chimes.

---

## System Architecture

```mermaid
flowchart LR
    subgraph PY["Python ML Export Pipeline (Offline)"]
        P1["Ultralytics YOLO26n (.pt)"] -->|nms=False, simplify=True| P2[("yolo26n.onnx")]
    end

    subgraph NET["Real-Time .NET 10 Runtime"]
        V["Video Capture<br/>Webcam / RTSP / MP4<br/>(OpenCvSharp)"] -->|640x640 Letterbox<br/>NCHW Float Tensor| D["Yolo26Detector<br/>Microsoft.ML.OnnxRuntime"]
        P2 -.->|Loaded at startup| D
        D -->|Filtered Detections| T["IouTracker<br/>Persistent Track IDs"]
        T -->|Bottom-Center Foot Points| E["BreachEvaluator<br/>Ray-Casting & Tripwires"]
        E -->|Cropped Evidence +<br/>Audit Record| DB[("SQL Server<br/>Zones & BreachEvents")]
    end

    subgraph UI["Security Operations Console"]
        E -->|SignalR Push + MJPEG| W["Interactive Zone Designer<br/>KPI Strip & Evidence Lightbox"]
        W -->|PUT /api/stream/zones| DB
    end
```

### Architectural Decisions
1. **Pure C# Math Core (`ZoneGuard.Core`):** Geometry, tracking, and breach state machines contain zero native OpenCV or OS-specific dependencies. This guarantees clean separation of concerns and lets the xUnit suite run natively on Linux CI runners (`ubuntu-latest`).
2. **In-Process ONNX over REST/gRPC:** Running inference directly inside the .NET `BackgroundService` eliminates per-frame image encoding/decoding and IPC network latency, keeping the single-binary deployment simple and responsive.
3. **Normalized Zone Coordinates:** Decoupling stored zone definitions from pixel resolution allows operators to draw zones in any browser viewport size and immediately enforce them on any camera resolution.

---

## Applied Math & Algorithms

| Component | Algorithm / Formula | Purpose |
| :--- | :--- | :--- |
| **Preprocessing** | Aspect-ratio-preserving Letterbox (`640×640`, pad `114`) + inverse affine mapping | Prevents distortion of people/vehicles while mapping detections cleanly back to original frame coordinates |
| **Ground Projection** | Foot point $\left(\frac{x_1 + x_2}{2},\; y_2\right)$ | Anchors each bounding box to the ground plane where the person or vehicle stands |
| **Polygon Inclusion** | Even-odd horizontal ray-casting | Determines whether a foot point lies inside arbitrary convex or concave polygons |
| **Tripwire Crossing** | 2D vector cross-product orientation test on $(p_{t-1} \to p_t)$ vs. $(q_1 \to q_2)$ | Detects exact line crossings between consecutive tracked positions |
| **Identity Association** | Greedy highest-IoU bipartite assignment with class matching & missed-frame grace | Preserves persistent track IDs across frames without heavyweight ReID models |
| **Alarm Deduplication** | Per-`(TrackId, ZoneId)` dwell timer & tripwire cooldown state machine with auto-pruning | Prevents alert storms while keeping memory bounded during 24/7 operation |

---

## Project Structure

```text
ZoneGuard/
├── .github/
│   └── workflows/
│       └── ci.yml                       # Automated .NET 10 build/test + Python syntax check
├── python-export/
│   ├── export_yolo26.py                 # Exports NMS-free yolo26n.onnx & verifies ONNX Runtime parity
│   └── requirements.txt                 # Ultralytics, ONNX, ONNX Runtime, OpenCV dependencies
├── dotnet/
│   ├── ZoneGuard.slnx                   # Visual Studio solution (.NET 10)
│   ├── ZoneGuard.Core/                  # Pure C# domain models, geometry, tracking & breach engine
│   │   ├── Engine/BreachEvaluator.cs
│   │   ├── Geometry/ZoneGeometry.cs
│   │   ├── Models/ZoneModels.cs
│   │   └── Tracking/IouTracker.cs
│   ├── ZoneGuard.Api/                   # ASP.NET Core 10 API, ONNX vision pipeline, SignalR & UI
│   │   ├── Controllers/StreamController.cs
│   │   ├── Data/ZoneGuardDbContext.cs
│   │   ├── Hubs/BreachHub.cs
│   │   ├── Models/yolo26n.onnx
│   │   ├── Services/VideoPipelineService.cs
│   │   ├── Services/ZoneStore.cs
│   │   ├── Vision/Yolo26Detector.cs
│   │   └── wwwroot/index.html
│   └── ZoneGuard.Tests/                 # xUnit test suite for ZoneGuard.Core
│       └── ZoneMathTests.cs
└── README.md
```

---

## Tech Stack

| Layer | Technologies |
| :--- | :--- |
| **Runtime & Backend** | C#, .NET 10, ASP.NET Core Web API, `BackgroundService` |
| **Computer Vision & AI** | Ultralytics YOLO26n, `Microsoft.ML.OnnxRuntime`, `OpenCvSharp4` |
| **Real-Time Streaming** | ASP.NET Core SignalR, HTTP MJPEG (`multipart/x-mixed-replace`) |
| **Frontend Console** | Vanilla HTML5 / CSS3 / JavaScript, HTML5 Canvas API, Web Audio API |
| **Persistence** | Entity Framework Core 10, SQL Server LocalDB |
| **Quality & DevOps** | xUnit, GitHub Actions CI (`ubuntu-latest`) |

---

## Getting Started (Visual Studio)

### Prerequisites
* **Visual Studio** with the **.NET 10 SDK** installed
* **SQL Server LocalDB** (included with the Visual Studio *ASP.NET and web development* or *Data storage and processing* workload)
* *(Optional)* **Python 3.12** if you want to re-export or customize the ONNX model weights

### Setup & Run
1. **Clone the repository** and open `dotnet/ZoneGuard.slnx` (or `.sln`) in Visual Studio.
2. **Verify the ONNX model:** Confirm `dotnet/ZoneGuard.Api/Models/yolo26n.onnx` is present with **Build Action** set to `Content` and **Copy to Output Directory** set to `Copy if newer`.
3. **Configure your video source** in `dotnet/ZoneGuard.Api/appsettings.json` (see Configuration below).
4. **Set Startup Project:** Right-click **`ZoneGuard.Api`** in Solution Explorer → **Set as Startup Project**.
5. **Run (`F5`):** EF Core automatically creates `ZoneGuardDb` on first launch and seeds a default polygon perimeter and gate tripwire.
6. **Open the Operations Console:** Navigate to `http://localhost:5031/` (or the port shown in your Visual Studio launch window).

### Re-Exporting the Model (Optional)
If you want to regenerate `yolo26n.onnx` or swap to another YOLO26 variant (`yolo26s`, `yolo26m`), run `python-export/export_yolo26.py` inside a Python 3.12 virtual environment with `python-export/requirements.txt` installed. The script exports the NMS-free ONNX graph, copies it directly into `dotnet/ZoneGuard.Api/Models/`, and runs an `onnxruntime` verification check.

---

## Configuration

Edit `dotnet/ZoneGuard.Api/appsettings.json` (or override locally in `appsettings.Development.json`):

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=(localdb)\\mssqllocaldb;Database=ZoneGuardDb;Trusted_Connection=True;MultipleActiveResultSets=true"
  },
  "ZoneGuard": {
    "VideoSource": "0",
    "ConfidenceThreshold": 0.40
  }
}
```

| Setting | Accepted Values | Notes |
| :--- | :--- | :--- |
| `ZoneGuard:VideoSource` | `"0"` (default webcam), `"rtsp://user:pass@ip:554/stream"`, or `"C:\\path\\to\\demo.mp4"` | Local `.mp4` files loop seamlessly for continuous demos |
| `ZoneGuard:ConfidenceThreshold` | `0.0` – `1.0` (default `0.40`) | Minimum YOLO26 detection confidence required before tracking |
| `ConnectionStrings:DefaultConnection` | Any SQL Server / LocalDB connection string | Database schema is created automatically via EF Core on startup |

---

## API & SignalR Reference

### REST & Streaming Endpoints

| Method | Endpoint | Description |
| :--- | :--- | :--- |
| `GET` | `/api/stream/live` | Live MJPEG stream with rendered danger zones, tripwires, tracked boxes, foot points, and HUD |
| `GET` | `/api/stream/status` | Returns current stream status, inference FPS, active track count, active zones, and latest 30 breaches |
| `PUT` | `/api/stream/zones` | Persists an updated list of normalized `ZoneDefinition` objects to SQL Server and applies them live |
| `POST` | `/api/stream/breaches/{id}/acknowledge` | Marks a persisted breach record as acknowledged |

### SignalR Hub (`/hubs/breaches`)

| Event Name | Direction | Payload Summary |
| :--- | :--- | :--- |
| `BreachDetected` | Server → Client | Persisted `BreachEventEntity` (`id`, `zoneName`, `zoneType`, `trackId`, `label`, `confidence`, `dwellSeconds`, `snapshotUrl`, `timestampUtc`) |
| `TelemetryUpdated` | Server → Client | 1 Hz health snapshot (`fps`, `activeTracks`, `status`) |

---

## Testing & Continuous Integration

Run the unit test suite in Visual Studio via **Test → Run All Tests** (`Ctrl+R, A`).

`ZoneGuard.Tests/ZoneMathTests.cs` verifies all core spatial and stateful behaviors:
* **Concave Polygon Ray-Casting:** Confirms points inside both legs of an L-shaped danger zone return `true` while points inside the concave cutout return `false`.
* **Tripwire Crossing Geometry:** Confirms perpendicular crossings trigger while parallel movement alongside the wire is ignored.
* **IoU Track Continuity:** Verifies persistent `TrackId` retention and accurate `PreviousFootPoint` → `CurrentFootPoint` transitions across frames.
* **Dwell-Time & Deduplication:** Verifies alerts stay suppressed below `MinDwellSeconds`, fire once the threshold is reached, and do not spam duplicates while the subject remains inside.

Every push and pull request runs `.github/workflows/ci.yml` on `ubuntu-latest`, verifying a clean Release build, all xUnit tests, and Python export script syntax.

---

## Roadmap

* [ ] **PPE Safety Compliance Mode:** Fine-tune YOLO26n on hard-hat and hi-vis vest datasets to detect safety gear violations inside active work zones.
* [ ] **GPU Acceleration:** Optional CUDA / DirectML execution provider selection in `Yolo26Detector` for high-FPS multi-camera deployments.
* [ ] **Kalman Filter / ByteTrack Upgrade:** Velocity-aware motion prediction for crowded scenes with frequent occlusions.
* [ ] **Multi-Camera Grid:** Concurrent pipeline workers for monitoring 4+ RTSP streams from one dashboard.

---

## Author

**Nkosingiphile Mthabela** — *Mbatha's TechSolutions*  
Software Development & Information Systems