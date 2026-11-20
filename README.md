# Multi-Language TCP Load Balancer

A TCP load balancer split across three languages: a Rust routing engine, a C++ forwarding front end, and a C# management API. A set of Node.js test servers acts as the backends.

## Overview

The project explores how the core responsibilities of a load balancer fit together: accepting connections, choosing a backend, relaying traffic, and tracking backend health. Each component runs as its own process.

- **Rust core.** Accepts client connections, picks a healthy backend in round-robin order, and relays traffic in both directions.
- **C++ forwarder.** Accepts connections on a separate port and relays them to the Rust core.
- **C# management API.** Monitors backend health and serves a REST interface over a backend registry.
- **Node.js test servers.** Three HTTP backends that include their own name in every response.

The C# API currently runs independently of the routing path. It keeps its own list of backends, and changes made through it do not affect how the Rust core routes traffic.

This is an experimental project, not production software.

## Implementation Overview

- **TCP (layer 4) proxying.** Traffic is relayed as raw bytes without being parsed, so the design is not tied to HTTP.
- **Round-robin selection** over the backends currently marked healthy.
- **Active health checks** that try to open a TCP connection to each backend:
  - the Rust core checks every 5 s, and the results drive routing;
  - the C# API checks every 3 s, and the results are reported over REST.
- **Asynchronous I/O in Rust** using Tokio tasks.
- **Multithreaded C++ forwarder** with `select()`-based relaying, a backend connection pool, and an atomic byte counter.
- **REST management API** for listing, adding, and removing backends, plus summary stats and a liveness endpoint.
- **C-compatible exports.** The C++ code defines `extern "C"` functions, and the Rust crate is also configured to build as a `cdylib`. No component uses these exports yet.

## Architecture

```mermaid
flowchart LR
    client(["Client"])
    admin(["Operator"])

    subgraph data["Data path"]
        cpp["C++ forwarder<br/>:9090"]
        rust["Rust load balancer<br/>:8080"]
    end

    subgraph pool["Test backends (Node.js)"]
        b1["Backend-1<br/>:8081"]
        b2["Backend-2<br/>:8082"]
        b3["Backend-3<br/>:8083"]
    end

    api["C# management API<br/>:5000"]

    client --> cpp
    client --> rust
    cpp -->|"TCP relay"| rust
    rust -->|"round robin"| b1
    rust --> b2
    rust --> b3
    rust -.->|"health checks (5 s)"| pool
    admin -->|"REST"| api
    api -.->|"health checks (3 s)"| pool
```

Clients can connect to the Rust core directly on port 8080, or go through the C++ forwarder on port 9090, which always relays to `127.0.0.1:8080`. The C# API probes the same backends but has no connection to the Rust or C++ processes.

## Tech Stack

| Component | Technology | Role |
|---|---|---|
| `rust-core/` | Rust 2021, Tokio, Serde | Routing engine: accepts connections, selects backends, relays traffic, runs health checks |
| `cpp-engine/` | C++17, POSIX sockets, `std::thread` | Front-end TCP forwarder with connection pooling and byte counting |
| `csharp-api/` | C#, ASP.NET Core (.NET 8) | Management API with a background health-check service |
| `test-servers/` | Node.js (built-in `http` module) | Three HTTP backends for exercising the load balancer |

## How It Works

### TCP forwarding

For each accepted connection, the Rust core chooses a backend, opens a TCP connection to it, and starts two Tokio tasks: one copies bytes from client to backend, the other from backend to client. The C++ forwarder follows the same pattern with one OS thread per client. That thread uses `select()` to wait on both sockets and relays data through 16 KB buffers.

Because forwarding happens at the TCP level, a backend is chosen once per connection, not once per HTTP request.

### Round-robin selection

The backend list sits behind a shared `RwLock`. To choose a backend, the core filters the list to healthy entries and advances a shared index, taking it modulo the number of healthy backends. If nothing is healthy, the client connection is closed.

### Health checking

A background Tokio task tries to open a TCP connection to each backend every 5 seconds and records the result in that backend's `healthy` flag. A backend that stops accepting connections drops out of the rotation, and it rejoins once it accepts connections again. The C# API runs its own check loop as an ASP.NET Core `BackgroundService`, probing all registered backends in parallel every 3 seconds.

### Concurrency

| Component | Model |
|---|---|
| Rust core | Tokio task per connection; `RwLock` around the backend list, so many routing decisions can read it at once while health checks take an exclusive write |
| C++ forwarder | Detached thread per connection; mutex around the connection pool; `std::atomic` byte counter |
| C# API | `ConcurrentDictionary` backend registry; `Task.WhenAll` for parallel probes |

## Getting Started

### Prerequisites

- [Rust toolchain](https://rustup.rs) (`cargo`)
- A C++17 compiler and `make` (Linux or macOS; POSIX sockets are required)
- [.NET 8 SDK](https://dotnet.microsoft.com/download)
- Node.js (no npm packages are required)

### Running locally

Run each component in a separate terminal from the repository root, starting with the backends. Ports and backend addresses are hardcoded in the source.

```bash
# 1. Test backends on ports 8081-8083
node test-servers/backends.js

# 2. Rust load balancer on port 8080
cd rust-core && cargo run --release

# 3. (Optional) C++ forwarder on port 9090
cd cpp-engine && make && ./forwarder

# 4. (Optional) C# management API on port 5000
cd csharp-api && dotnet run
```

> **macOS note:** the AirPlay Receiver listens on port 5000 by default. If the API cannot bind to that port, turn off AirPlay Receiver in System Settings → General → AirDrop & Handoff.

## Usage

### Test backends

Each backend answers every request with JSON that identifies it:

```bash
curl http://localhost:8081/hello
# {"server":"Backend-1","timestamp":"2026-11-20T20:04:29.373Z","path":"/hello","method":"GET"}
```

### Through the load balancer

The Rust core assigns each new connection to the next healthy backend, so repeated requests are expected to rotate across the three servers:

```bash
for i in 1 2 3 4 5 6; do curl -s http://localhost:8080/; echo; done
```

Requests sent to the C++ forwarder (`http://localhost:9090/`) are relayed to the Rust core and follow the same path from there.

### Management API

| Method | Path | Description |
|---|---|---|
| `GET` | `/health` | Liveness check: `{"status":"healthy","timestamp":...}` |
| `GET` | `/api/backends` | List registered backends with their health status |
| `GET` | `/api/backends/{id}` | Get one backend (`404` if unknown) |
| `POST` | `/api/backends?id={id}` | Register a backend from a JSON body (`201`, or `409` if the ID exists) |
| `DELETE` | `/api/backends/{id}` | Remove a backend (`204`, or `404` if unknown) |
| `GET` | `/api/stats` | Total and healthy backend counts |

The registry starts with `backend1`, `backend2`, and `backend3`, which point to the test servers. To register a new backend:

```bash
curl -X POST 'http://localhost:5000/api/backends?id=backend4' \
     -H 'Content-Type: application/json' \
     -d '{"host":"127.0.0.1","port":8084}'
```

The health-check service starts probing the new backend on its next cycle. Because the registry is separate from the Rust core, the new backend is not added to the routing rotation.

## Design Considerations

- **Layer 4 vs. layer 7.** Relaying raw TCP keeps the data path simple and protocol-agnostic. The cost is that the proxy cannot route by path or header, add forwarding headers, or spread the requests of a single keep-alive connection across backends.
- **Async tasks vs. OS threads.** The Rust core and the C++ forwarder take two different approaches to concurrent connections. Tokio tasks are cheap to create and are scheduled across a small pool of threads. A thread per connection is easier to follow but costs a full stack per client, and `select()` can only watch a limited range of file descriptors.
- **Read-heavy shared state.** Routing reads the backend list on every connection, while health checks write to it only every few seconds. An `RwLock` lets reads proceed in parallel. The tradeoff is that routing waits whenever the health checker holds the write lock.
- **Connect-based health checks.** Opening a TCP connection is cheap and works for any protocol. It shows that a backend is accepting connections, not that it is serving correct responses.
- **Connection reuse at layer 4.** Pooling backend connections saves a TCP handshake per client, but a TCP connection carries the session state of whoever used it last. A connection that is still open, and passes a liveness check, is not necessarily safe to hand to a different client. Safe reuse requires understanding the protocol well enough to know that an exchange has fully completed, which is why backend connection pooling is typically a layer-7 feature.
- **Control plane vs. data plane.** Routing (Rust/C++) is kept separate from management (C#). The C ABI exports leave room for in-process integration later. For now, the two sides do not share state.

## Future Improvements

Configuration is currently hardcoded, and there is no automated test suite yet. Possible next steps:

- Connect the C# API to the Rust core so that registry changes affect routing and the stats reflect real traffic
- Load ports and backend lists from configuration files or environment variables
- Add integration tests that start the test backends and check rotation, health-based exclusion, and failover
- Add connect timeouts, retry on another backend, and logging to the data path
- Add HTTP-level health checks and least-connections or weighted selection
- Replace `select()` in the C++ forwarder with `poll`/`epoll`/`kqueue`
