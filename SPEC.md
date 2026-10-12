# Ripple — Specification

> Working name. Rename freely.

Ripple is a programming paradigm and visual tool where a program has **no organizational structure except the data flow between variables**. There are no classes (except plain data records), no namespaces, no folders. A program is a flat set of variables and functions. Each function reads some variables and writes others, and the system derives everything from that read/write graph: execution order, triggering, and how the program is navigated in the editor.

The source syntax is C#. Every fragment is valid C# and is compiled with Roslyn.

**Important:** this paradigm applies to programs *written in* Ripple (like the demo game). The Ripple toolchain itself is an ordinary C# solution with normal projects, classes, and folders.

---

## 1. Goals and non-goals

Goals for this prototype:

- Define the language rules precisely and enforce them with a Roslyn-based analyzer.
- Extract the read/write graph from source and expose it as JSON and in a CLI dump.
- Run programs with a frame-based scheduler whose order is derived from the graph.
- Support game-style programs: per-entity data, events, input, rendering via Raylib.
- Hot reload individual functions while the program runs, preserving all state.
- Provide a browser-based visual editor centered on variables: pick a variable, see its writers and readers, edit functions inline.
- Prove it all works with an Asteroids demo game, verified by automated headless tests.

Non-goals for now: performance tuning, multithreading, networking, asset pipelines, full C# feature support, self-hosting the editor in Ripple.

---

## 2. Tech stack

- .NET 8 (or latest LTS available), C#.
- `Microsoft.CodeAnalysis.CSharp` (Roslyn) for parsing, semantic analysis, rewriting, and in-memory compilation.
- `Raylib-cs` (latest from NuGet) for window, input, 2D drawing.
- ASP.NET Core minimal APIs + WebSockets for the editor backend.
- Editor frontend: a single static HTML/JS page with no build step. Cytoscape.js for the graph (with a layered layout such as `cytoscape-dagre` or ELK), Monaco editor for code. Load both from CDN.
- xUnit for tests.
- Entity storage: write a simple in-house sparse-set or dictionary-based store. Do not pull in an external ECS library; clarity matters more than speed here.

---

## 3. Program storage

A Ripple program is a single **flat directory** (e.g. `demo/asteroids/`) of `.cs` files, **one top-level declaration per file**, named after the declaration (`Score.cs`, `Integrate.cs`, `AsteroidHit.cs`). Subdirectories are an error.

This flat directory is purely a storage format (git-friendly, easy to diff). It is not an organizational tool, and the editor never shows it as a file tree.

Each file contains only the declaration — no `using`, `namespace`, or class wrapper. The compiler supplies a fixed set of usings (`System`, `System.Numerics`, `System.Linq`, `System.Collections.Immutable`, `Ripple.Builtins`).

---

## 4. Language rules

All fragments are concatenated into a synthetic `public static partial class RippleProgram { ... }` for analysis and compilation. Declaration kinds are determined purely by shape:

### 4.1 Global variables

A field declaration with an initializer is a global state variable.

```csharp
int Score = 0;
```

- The initializer must be a constant expression or a call to a pure helper with constant arguments. It may not reference other variables.
- The type must be immutable: primitives, `string`, enums, `struct`s, `record`/`record struct` types, `System.Collections.Immutable` collections, `Vector2`, etc. Mutable reference types (`List<T>`, arrays, non-record classes) are an analyzer error. This keeps every change visible as an assignment.
- Assigning to a member of a struct variable (`ShipPos.X = 3`) counts as a write to the whole variable.

### 4.2 Component tables (per-entity variables)

```csharp
Component<Vector2> Position;
Component<float> Radius;
```

A component is a table mapping `Entity` → value. Component value types have the same immutability rules as globals. Operations available in global listeners:

- `Position[e]` — read (throws if absent). `Position[e] = v` — write.
- `Position.Has(e)`, `Position.TryGet(e, out v)` — read.
- `foreach (var (e, value) in Position)` — read.
- `Position.Remove(e)` — write.

### 4.3 Events

```csharp
Event<AsteroidHit> AsteroidHits;
```

- `AsteroidHits.Emit(x)` — write.
- `foreach (var hit in AsteroidHits)` — read.
- The runtime clears all events at the end of each frame.

### 4.4 Records

`record` and `record struct` declarations define data types. They may have properties and constructors only. Methods (other than compiler-generated ones) are an analyzer error.

### 4.5 Global listeners

A `void` method with **no parameters** is a global listener. It may read and write any variables.

```csharp
void ScoreOnHit()
{
    foreach (var hit in AsteroidHits)
        Score += 100;
}
```

### 4.6 Per-entity listeners

A `void` method whose parameters are **all** `ref` or `in` parameters whose **names match component variables** (with matching types), optionally plus a leading `Entity` parameter, is a per-entity listener. It runs once per entity that has all of the named components.

```csharp
void Integrate(ref Vector2 Position, in Vector2 Velocity)
{
    Position += Velocity * DeltaTime;
}
```

- `ref` = read and write that component. `in` = read only.
- The body may also read/write globals, emit events, and read other component tables by index.
- `[Previous] in T Name` reads the previous frame's value (see 5.4).

### 4.7 Helpers

Any method that is not a listener (it has a return value, or non-component parameters) is a helper. **Helpers must be pure**: they may not reference any global variable, component, or event. This is an analyzer error. This rule keeps the graph honest: all reads and writes are visible at the listener level.

### 4.8 Built-ins (provided by `Ripple.Builtins`, written only by the runtime)

- Variables: `float Time`, `float DeltaTime`, `long FrameCount`, `int ScreenWidth`, `int ScreenHeight`, `InputState Keys`.
- `InputState` is immutable: `Keys.Down(Key.Left)`, `Keys.Pressed(Key.Space)`, `Keys.Released(...)`. `Key` is an enum mapped to Raylib keys.
- `Entity Spawn()`, `void Destroy(Entity e)`: both write the built-in `Entities` variable. Structural changes are buffered: spawned entities and their component values become visible to queries next frame; destroyed entities disappear at end of frame.
- `float RandomFloat()`, `float RandomRange(float min, float max)`: backed by a seeded RNG owned by the runtime. Exempt from purity rules. Determinism: same seed + same input script = same run.
- Drawing functions (`DrawCircleLines`, `DrawLine`, `DrawText`, `DrawTriangleLines`, `ClearBackground`, etc.): thin wrappers over Raylib. Only callable from sink listeners (see 5.5); analyzer error elsewhere.
- `T Previous<T>(T variable)`: see 5.4.

### 4.9 Disallowed

Classes (except records), interfaces, namespaces, `static` modifiers, `async`/`await`, `unsafe`, threads, `System.Random`, file/network I/O, reflection. Lambdas and local functions are allowed; reads/writes inside them count toward the enclosing listener.

---

## 5. Analysis and execution semantics

### 5.1 Graph extraction

Use Roslyn's `IOperation` tree, not raw syntax. For each listener, collect:

- Reads: `IFieldReferenceOperation` / property references on variables, component indexer reads, enumeration of components/events, method calls on immutable variable values, `in` parameters.
- Writes: assignment targets (simple, compound, increment/decrement, `ref`/`out` arguments), component indexer sets, `.Remove`, `.Emit`, `Spawn`/`Destroy`, `ref` parameters.
- Previous-reads: reads through `Previous(...)` or `[Previous]` parameters.

The graph is bipartite: variable nodes and function nodes, with edges `read`, `write`, `previousRead`.

### 5.2 Ordering

Each frame, all listeners are ordered by a topological sort of the graph where a writer of X must run before every reader of X.

- Self-edges (a listener that reads and writes the same variable, e.g. `Score += 100`) are ignored for ordering and triggering.
- `previousRead` edges are ignored for ordering.
- Any other cycle is a **compile error** that lists the cycle and suggests breaking it with `Previous`.
- Ties are broken by name, so order is deterministic.
- A variable with more than one writer is allowed but produces a **warning** (multi-writer). The editor highlights it.

### 5.3 Triggering

Each frame:

1. Runtime writes built-ins (`Time`, `DeltaTime`, `FrameCount`, `Keys`, screen size).
2. Walk listeners in topological order:
   - **Per-entity listeners** run every frame.
   - **Global listeners** run if any variable they read changed this frame (changed = written with a different value; component tables count as changed on any write; events count as changed if non-empty), or on frame 0. Because `DeltaTime` changes every frame, any listener reading it effectively runs every frame.
3. Run sinks (5.5).
4. Snapshot variables used via `Previous`, clear events, apply buffered spawns/destroys.

Writes that don't change a value (by `Equals`) do not mark the variable as changed.

### 5.4 Previous

`Previous(X)` returns X's value as of the end of the previous frame (on frame 0, the current initial value). It works for globals, components (`Previous(Position)[e]`), and as `[Previous]` on per-entity parameters. The runtime snapshots only variables that are actually read via `Previous`.

### 5.5 Sinks

A listener that **writes no variables** is a sink. Sinks run after all other listeners, inside Raylib's `BeginDrawing`/`EndDrawing`, in topological-then-name order. Drawing built-ins are only legal in sinks. This rule is derived from the graph, so no attributes are needed.

### 5.6 Compilation and state

- Load fragments → analyze → rewrite with a `CSharpSyntaxRewriter` so every variable access goes through a runtime state store (e.g. `Score` becomes a generated property backed by `__state`). The state store lives in the host, **outside** the compiled assembly.
- Compile in memory and load into a collectible `AssemblyLoadContext`.
- The runtime records per frame which listeners ran and which variables changed (for the editor).

### 5.7 Hot reload

- Watch the program directory. On change, re-run analysis and compilation.
- On success, swap the assembly at the next frame boundary. State is preserved because it lives in the host store. New variables are initialized; removed variables are dropped; a variable whose type changed is reinitialized with a warning.
- On failure, keep running the old code and report diagnostics (console + editor).

---

## 6. Toolchain structure (normal C#)

```
src/
  Ripple.Core/       fragment loading, analyzer, graph model, diagnostics
  Ripple.Compiler/   rewriter, in-memory compilation, AssemblyLoadContext management
  Ripple.Runtime/    state store, entity store, events, scheduler, built-ins, Raylib host
  Ripple.Editor/     ASP.NET backend + static frontend (wwwroot)
  Ripple.Cli/        command-line entry point
tests/
  Ripple.Tests/      analyzer, scheduler, runtime, and demo-game tests
demo/
  asteroids/         the demo program (flat directory of fragments)
```

### CLI

- `ripple graph <dir> [--json]` — print the graph (text: each variable with its writers and readers; JSON: schema below). Also prints diagnostics.
- `ripple check <dir>` — analyze only; nonzero exit on errors.
- `ripple run <dir> [--seed N] [--editor] [--port 5050]` — run with a window; `--editor` also serves the editor.
- `ripple run <dir> --headless --frames N [--input script.json] [--dump-state out.json]` — run without a window or sinks, with scripted input, and dump final state.
- `--screenshot-every N --screenshot-dir path` — when a display is available, save PNGs (Raylib `TakeScreenshot`) so results can be inspected visually.

Input script format: a list of `{ "frame": 10, "down": ["Left"], "pressed": ["Space"] }` entries; keys stay down until a later entry changes them.

### Graph JSON schema

```json
{
  "nodes": [
    { "id": "Score", "kind": "global", "type": "int" },
    { "id": "Position", "kind": "component", "type": "Vector2" },
    { "id": "AsteroidHits", "kind": "event", "type": "AsteroidHit" },
    { "id": "Integrate", "kind": "perEntityListener" },
    { "id": "ScoreOnHit", "kind": "globalListener" },
    { "id": "DrawHud", "kind": "sink" },
    { "id": "Wrap", "kind": "helper" },
    { "id": "DeltaTime", "kind": "builtin", "type": "float" }
  ],
  "edges": [
    { "from": "Integrate", "to": "Position", "kind": "write" },
    { "from": "Velocity", "to": "Integrate", "kind": "read" },
    { "from": "Position", "to": "Bounce", "kind": "previousRead" }
  ],
  "order": ["..."],
  "diagnostics": [{ "severity": "warning", "code": "RP010", "message": "...", "fragment": "Score" }]
}
```

Edges always point in data-flow direction: variable → reader, writer → variable.

---

## 7. Visual editor

Served at `http://localhost:5050` when running with `--editor`. One static page, no build step.

### Backend API

- `GET /api/graph` — graph JSON (as above).
- `GET /api/fragments/{name}` / `PUT /api/fragments/{name}` / `POST /api/fragments` / `DELETE /api/fragments/{name}` — read and edit fragments (writes go to disk, which triggers hot reload).
- `WS /api/live` — pushes at ~10 Hz: current values of subscribed variables, listeners that ran since the last message, latest diagnostics, and a "graph changed" notice after reloads. Client sends `{ "subscribe": ["Score", "Lives"] }`.

### Frontend features (in priority order)

1. **Search and pin**: a search box over all variables; pinning a variable adds it to the focus view.
2. **Focus view**: pinned variables in the center, their writers on the left, their readers on the right, laid out left-to-right. Clicking any node expands one hop further. A "clear" button resets.
3. **Inline editing**: clicking a function opens it in Monaco; saving writes the fragment. Compile errors appear inline without stopping the game.
4. **Live overlay**: values shown next to pinned variables; listeners flash when they run.
5. **Visual encoding**: distinct shapes for global vs component vs event vs builtin variables, and for global listener vs per-entity listener vs sink. Multi-writer variables get a warning badge. `previousRead` edges are dashed.
6. **Saved lenses**: a named set of pinned variables, saved to `<program>/.lenses.json` (the one non-fragment file allowed). Lenses replace folders.
7. Stretch: "suggest groupings" using community detection (e.g. Louvain) on the graph.

---

## 8. Demo game: Asteroids

Lives in `demo/asteroids/`. Uses primitive vector drawing only (no assets). It must be playable and must exercise every language feature.

Gameplay:

- Ship rotates (Left/Right), thrusts (Up) with slight drag, wraps around the screen edges.
- Space fires bullets that wrap and expire after a lifetime.
- Large asteroids split into two medium; medium into two small; small are destroyed. Points per size.
- Asteroids bounce off each other.
- Ship collision with an asteroid costs a life and respawns the ship with a short invulnerability (blinking).
- Clearing all asteroids starts a new, larger wave.
- Zero lives → game over screen; Enter restarts.
- HUD shows score, lives, and wave.

Required feature coverage (the tests should confirm these appear in the graph):

| Feature | Example in the demo |
|---|---|
| Global variables, reactive listener | `Score`, `Lives`, `Wave`, `GameOver` |
| Component tables | `Position`, `Velocity`, `Rotation`, `Radius`, `Lifetime`, `AsteroidSize`, `Ship`, `Bullet` |
| Per-entity listener | `Integrate(ref Vector2 Position, in Vector2 Velocity)`, `WrapScreen`, `ExpireBullets` |
| Events | `AsteroidHits`, `ShipHits` |
| Self read/write | `Score += ...` in `ScoreOnHit` |
| Multi-writer warning | `Score` written by `ScoreOnHit` and `Restart` |
| Cycle broken with `Previous` | `AsteroidBounce` reads `Previous(Position)`, writes `Velocity`; `Integrate` reads `Velocity`, writes `Position` |
| Pure helpers | `Wrap(Vector2, int, int)`, `CirclesOverlap(...)`, `ShipVertices(...)` |
| Spawn/Destroy | splitting asteroids, firing, expiring bullets |
| Sinks | `DrawShip`, `DrawAsteroids`, `DrawBullets`, `DrawHud`, `DrawGameOver` |

---

## 9. Milestones

Work through these in order. Each milestone ends with a passing `dotnet build` and `dotnet test`. Update the checklist in `PROGRESS.md` as you go and record any deviation from this spec, with reasoning, in `DECISIONS.md`.

**M1 — Analyzer and graph.** Fragment loader, declaration classification, all rules in section 4, read/write extraction, diagnostics, `ripple graph` and `ripple check`. Tests: one small fixture program per rule, covering at least: simple read, simple write, compound assignment (read+write), `++`, struct member assignment, `ref`/`out` argument, component index read/write, `foreach` over component, event emit/read, lambda inside a listener, `Previous`, helper purity violation, mutable type violation, disallowed constructs, illegal cycle detection, multi-writer warning, sink detection.

**M2 — Runtime core (headless).** State store, rewriter, in-memory compilation, scheduler with ordering and triggering (section 5), globals only. Tests: execution order matches topology; reactive listeners skip when inputs unchanged; equal-value writes don't trigger; determinism with a seed.

**M3 — Entities and events.** Component tables, per-entity listeners, buffered Spawn/Destroy, events, `Previous` snapshots. Tests for each, including spawned entities appearing next frame and events clearing.

**M4 — Raylib host.** Window, input mapping, sinks inside the draw phase, scripted input, screenshots, `ripple run` with and without `--headless`.

**M5 — Demo game.** Build Asteroids per section 8. Tests (headless, scripted input):
- The graph contains every feature in the coverage table, with no errors and exactly the expected warnings.
- Holding Up for 60 frames moves the ship; it wraps when crossing an edge.
- Firing at a placed asteroid increases `Score` and produces two smaller asteroids.
- Running into an asteroid decrements `Lives`; at zero, `GameOver` is true; pressing Enter resets state.
- Two runs with the same seed and script produce identical dumped state.
If a display is available, also capture screenshots at several frames and inspect them.

**M6 — Hot reload.** File watching, assembly swap at frame boundary, state preservation, error recovery. Test: run headless, modify a fragment's source mid-run (e.g. change thrust strength), confirm behavior changes and state (score, entity count) is preserved; introduce a compile error and confirm the old code keeps running.

**M7 — Editor.** Backend API, WebSocket, and frontend features 1–5 from section 7, then 6. Verify the API with integration tests; verify the page loads and renders the Asteroids graph.

---

## 10. Working notes for the implementer

- The analyzer is the heart of the project. Make it solid and well tested before building on it.
- Diagnostics should be specific and actionable: name the fragment, the variable, and suggest a fix.
- Prefer simple, readable implementations over clever or fast ones.
- When the spec is ambiguous, choose the simplest option consistent with the core idea ("all organization comes from variable connections"), note it in `DECISIONS.md`, and continue.
- You can't watch the game run, so rely on headless tests with scripted input and dumped state, plus screenshots when a display exists (try `xvfb-run` on Linux if no display is present).
