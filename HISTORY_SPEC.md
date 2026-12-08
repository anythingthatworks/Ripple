# Ripple — History, Replay and the Why Chain

This spec adds a 10-second memory to the running program. With it you can:

- pause, slow time down, and step forward and backward one frame at a time;
- scrub back through recent frames, with the game window showing each past frame;
- change the code while scrubbed back and replay the same inputs with the new code;
- loop a stretch of play while you keep editing;
- ask "why does this variable have this value?" and follow the answer back through listeners and frames;
- watch any frame replay listener by listener with real values.

It also replaces randomness with **chaos**: pure, keyed functions. Then a change to one part of the code no longer
changes random values everywhere else.

The main uses are debugging, and understanding code you didn't write. This spec extends `SPEC.md`, `EDITOR_SPEC.md`
and `CODE_EDITING_SPEC.md`, and supersedes them where they conflict (noted inline). Record deviations in
`DECISIONS.md` and track progress in `PROGRESS.md`. Each milestone ends with a passing `dotnet build` and
`dotnet test`.

---

## Ground rules

1. **Record cheaply, replay to answer.** The live run records only what it needs to reproduce any frame exactly:
   input, host edits, and a snapshot per frame. Anything more detailed (mid-frame values, per-entity attribution,
   why chains) comes from re-running frames in a **sandbox** (H5), never from heavier recording in the live loop.
2. **Determinism is a tested property, not an assumption.** Every frame records a hash of its state. Replaying a
   frame with the same code must reproduce the same hash, and the tests check it (H2).
3. **Replays use the current code.** History stores state and input, never compiled programs. Seeking to a past
   frame and playing forward always runs today's code.
4. **Control lives in the editor.** The game window shows frames and takes over input when clicked (H3). It has no
   other controls.
5. **Do not slow down the live run.** Snapshots, hashes and the tape together stay within the budget in H2.

---

## H1. Chaos instead of randomness

### Why

`RandomFloat()` and `RandomRange()` draw from one seeded stream. Any edit that changes how many times a frame calls
them shifts every random value after it. A replay with new code then diverges in places the edit never touched, which
defeats H4. Chaos values are computed from explicit keys, so an edit changes only the values whose keys it changes.

### Built-ins

Add to `ProgramBase`, pure, and allowed in helpers:

```csharp
float Chaos(ChaosKey a, ChaosKey b = default, ChaosKey c = default, ChaosKey d = default);          // [0, 1)
float ChaosRange(float min, float max, ChaosKey a, ChaosKey b = default, ChaosKey c = default, ChaosKey d = default);
Vector2 ChaosDirection(ChaosKey a, ChaosKey b = default, ChaosKey c = default, ChaosKey d = default); // unit vector
```

- `ChaosKey` is a `readonly struct` with implicit conversions from `int`, `long`, `float`, `double`, `bool`, any enum,
  `Vector2`, `Entity` and `string`. A default key counts as absent, so `Chaos(1)` and `Chaos(1, default)` are equal.
- **The hash** is Ripple's own: SplitMix64-style mixing of each key's bit pattern plus a type tag. It never uses
  `GetHashCode` or `HashCode`. `-0.0f` is normalized to `0.0f` and every NaN to one canonical NaN. The algorithm is
  fixed by a test with hard-coded expected outputs, so it cannot change by accident between versions or processes.
- Hover, completion and signature help (CODE_EDITING_SPEC) document the keys. Their documentation explains the
  guidance on choosing keys below.

### Choosing keys

Write this in the built-in docs and the quick-fix descriptions. Use values from the game's own logic: loop indices,
wave numbers, event payload fields, positions, the frame a round started, and so on. **Do not use entity ids.** They
come from a counter, so spawning one extra entity shifts every id after it. Use `FrameCount` only when a value
should differ every frame.

### `RunSeed`

- A built-in read-only variable `long RunSeed`. It is the program's only source of real entropy, and the chaos rules
  do not apply to it.
- **Where it comes from:**
  - Windowed runs: generated once at startup with `RandomNumberGenerator`.
  - Headless runs: `0`.
  - `--run-seed N` overrides both.
- It is written to the tape, and replays use the recorded value. It never changes during a run, so it never triggers
  listeners. It survives hot reloads.
- It appears in the graph like the other built-ins.
- `RuntimeOptions.Seed`, `--seed` and `Rng` are removed.

### Enforcement

- **RP023 Randomness (error).** A call to `RandomFloat` or `RandomRange`. Both names stay declared on `ProgramBase`
  (marked obsolete, never run) so the analyzer can report RP023 instead of an unexplained CS0103. They stay reserved
  names.
- **Quick fix "Use Chaos".** Rewrites the call to `Chaos`/`ChaosRange`, with keys proposed from what's in scope:
  - the enclosing loop variable;
  - the fields of the `foreach` event payload;
  - `Wave`-like globals the listener already reads;
  - and a unique integer salt per call site in the fragment (`1`, `2`, ...), so two calls on one line differ.

  The fix never proposes an `Entity`. If nothing suitable is in scope, it proposes `FrameCount` plus the salt.
- **RP015 changes:**
  - The `System.Random` message now points to `Chaos`.
  - Banned: `System.Guid.NewGuid`, `System.HashCode`, and calls to `GetHashCode()` on any type.
  - Already banned through `System.Diagnostics` and `System.Environment`: `Stopwatch` and `Environment.TickCount`.
    Check that these stay covered.
- **RP024 Unstable order (warning).** Code iterates an `ImmutableHashSet<T>` or `ImmutableDictionary<K, V>` (or its
  `Keys`/`Values`) whose element or key type has a per-process hash. That means `string`, or a record, struct or tuple
  that contains a `string` at any depth. The iteration order can then differ between processes. Quick fix: switch to
  the `Sorted` variant. Hash-ordered collections of ints, enums or other stable types are fine.

### Demo

- `StartWave` and `SplitAsteroids` use chaos. `StartWave` keys on `RunSeed`, `RoundStart`, `Wave`, the asteroid index
  and a salt.
- `SplitAsteroids` keys on the hit's position and the piece index.
- A new global `RoundStart` is set to `FrameCount` by `Restart` and on the first frame. Then each round differs
  depending on when the player presses Enter (randomness from timing), and replays still match exactly.
- The demo's tests use `--run-seed`. Update tests that compare against a fixed dump.

---

## H2. Snapshots, tape and the cursor

### History

The runtime keeps a ring buffer of the last **600 frames** (10 s at 60 fps), aligned with the existing trace buffer.
It keeps one record per frame:

| Field | Contents |
|---|---|
| `Snapshot` | The full state at the **start** of the frame (see below) |
| `Input` | The frame's `InputState` |
| `HostEdits` | Direct state edits applied before the frame (`SetGlobal`, `SetComponent`, `SpawnNow`, `DestroyNow`, screen size), in order |
| `Trace` | The existing `FrameTrace`, plus event payloads (below) |
| `Hash` | Per-variable hashes of the state at the end of the frame, plus their combination |
| `CodeVersion` | `ProgramHost.Version` that ran it |

Together with `RunSeed`, `Snapshot` + `Input` + `HostEdits` are enough to recompute the frame exactly.

### What a snapshot contains

Values are immutable (RP008), so snapshots are **shallow**:

- **Globals:** a copy of the name → value-reference map.
- **Component tables:** a copy of each table's live entity → value-reference map. Switch `ComponentTable._live` to
  an `ImmutableSortedDictionary` so this copy costs only what changed; record the before/after cost in `DECISIONS.md`.
- **Previous-frame snapshots** of globals and tables.
- **Entities:** the live set, `NextId` and `Version`. Pending spawns and destroys must be empty at the frame boundary.
  Assert it.
- **Runtime fields:** `Time`, `FrameCount`, `Keys` (the previous `InputState`, needed for pressed/released
  detection), `ScreenWidth`, `ScreenHeight`.
- **Scheduler bookkeeping:** `_carryOver`, `_changedLastFrame`, `_runAllGlobals`.
- Not included: events (always empty at a frame boundary), `_failedListeners` and diagnostics (reporting state, not
  program state), and the compiled program (rule 3).

### Restoring

`Restore(snapshot)` replaces the state store's contents and the runtime fields, then re-attaches the **current**
program through the same path as a hot reload. That means `__Bind` and `ValueMigrator` do the work: record and enum
values from an older assembly are migrated, new variables are initialized, removed ones dropped, and retyped ones
reinitialized with RP018. Restoring a snapshot taken before a code change therefore behaves like a hot reload into
the past.

### Hashes

Each frame computes a stable hash for every variable that changed that frame (the frame's `changed` set) and reuses
the previous hash for the rest. The value hash serializes through `StateJson` into a 64-bit XxHash (System.IO.Hashing
is allowed in the toolchain). Hashes are used for:

- the determinism check (replaying a frame with unchanged code must reproduce its hash; a mismatch adds diagnostic
  RP102 "Nondeterminism at frame N in Score" and stops playback);
- divergence detection (H4).

### The cursor

The history has a **head** (the newest computed frame) and a **cursor** (the frame on screen). In live play, the
cursor is the head.

- **Seek(f).** Restore snapshot f, then run the sinks against it, so the game window shows frame f (sinks write
  nothing, so drawing any snapshot is safe). Frames after the cursor stay in the history until something replaces
  them (H3, H4).
- **Step back.** Seek(cursor − 1).
- **Step forward.** Recompute one frame from the cursor using its recorded input and host edits. With unchanged code
  this reproduces the recorded frame and checks its hash.
- **Seeking forward** past frames computed with older code recomputes them (H4). Each record's `CodeVersion` says
  whether it is current.

### Budget

Measured on the demo with the game running and the editor attached, recorded in `DECISIONS.md`:

- snapshot + hashes + tape add at most **0.3 ms** per frame (p95);
- the full history uses at most **64 MB**.

---

## H3. Playback, time scale and take-over

### Modes

| Mode | Input from | Advances |
|---|---|---|
| **Live** | the keyboard | at the time scale; the cursor is the head |
| **Paused** | — | only by step and seek |
| **Playback** | the tape | at the time scale, from the cursor forward |
| **Loop** | the tape | as playback, from the loop start to the loop end, repeating (H4) |

- **Pressing play while paused.** If the cursor is the head, the program goes Live. If it's behind the head, the
  program enters Playback.
- **When playback reaches the end of the tape,** it pauses there with the status "End of recording". From there,
  play, or a click into the game window, continues Live.
- **Taking over.** During Playback or Loop, keyboard input in the game window is ignored until you click into it.
  Clicking cuts the tape at the cursor: every record after the cursor is dropped, the mode becomes Live, and new input
  is recorded from there. The frame strip marks the cut. In Loop, a click works differently (see H4).

### Time scale

- Speeds 8×, 4×, 2×, 1×, ½×, ¼× and ⅒×. Keys `[` and `]` step through them, and a selector sits in the transport bar.
- The time scale applies to Live, Playback and Loop.
- **Time stays deterministic.** `DeltaTime` stays fixed. The time scale only decides how often a host tick runs a
  frame: `Advance` keeps a wall-clock accumulator and runs a frame when it reaches one frame interval ÷ scale. On the
  other ticks it redraws the current frame. Above 1× each host tick runs that many frames in a row
  (only the last is drawn). The state after N frames is identical at every speed (tested).
- Headless runs ignore the time scale.

### Game window overlay

The host draws a one-line status in the window's top corner, after the sinks, outside the program. Examples:
`PAUSED · frame 1503`, `PLAYBACK ¼× · click to take control`, `LOOP 1450–1620 · iteration 4`. Live mode at 1× shows
nothing.

### Editor: transport and frame strip

These revise EDITOR_SPEC B6 and B7.

- **Transport buttons:**

  | Button | Key | Does |
  |---|---|---|
  | Oldest | Home | seek to the oldest frame |
  | Step back | Shift+F10 | seek to cursor − 1 |
  | Play/Pause | F8 | toggle |
  | Step | F10 | one frame forward |
  | Head | End | jump to the head and go Live |
  | Speed selector | `[` `]` | change the time scale |
  | Loop | L | (H4) |

  Step and Step back are enabled while paused.
- **The frame strip becomes a scrubber.** A draggable playhead marks the cursor. Dragging it seeks continuously.
  Frames after the cursor are drawn normally while they're still valid, and in a ghost style once a code change has
  made them stale (H4). The strip also marks:
  - reloads: a tick with the code version;
  - the take-over cut;
  - the divergence point (H4);
  - the loop bracket.
- The status area shows the mode, the cursor frame, the head frame and the speed.
- **The Variables tab and hovers show values at the cursor frame** when the cursor isn't the head, read from its
  snapshot, labeled "at frame N".

---

## H4. Replay with new code, divergence and loops

### Edit while scrubbed back

When a reload succeeds while the cursor is behind the head (in Paused, Playback or Loop):

1. The new code is swapped in at the cursor by restoring the cursor's snapshot with the new program attached (H2,
   Restoring).
2. Frames after the cursor are marked stale, with their records kept as the **old timeline**: input, trace and
   hashes.
3. **What happens next depends on the mode:**
   - **Paused:** stays paused at the cursor.
   - **Playback:** keeps playing.
   - **Loop:** restarts the loop at its start (below).

   Pressing play replays the recorded inputs forward with the new code at the current speed. Each recomputed frame
   replaces its stale record.
4. **Divergence.** As frames are recomputed, their per-variable hashes are compared with the old timeline's. The first
   frame where any variable present in both differs is the **divergence point**. The strip marks it, and its tooltip
   names the variables, e.g. "diverged at frame 1512: Velocity, Position". A toast reports it once.
5. Variables that exist on only one side don't count as divergence. They are listed separately in the tooltip.

A reload while the cursor is the head behaves as it does today.

### Loops

- **Setting a loop.**
  - Drag across the frame strip to select a range, then press Loop (L).
  - Pressing Loop with no selection loops the last 2 seconds before the cursor.
  - The range must lie inside the history when it is created.
- **Playing.** The loop plays the tape from the start to the end at the current speed, then restores the start
  snapshot and repeats. The status counts iterations.
- **Pinned.** The loop's start snapshot and its stretch of tape are kept even after they age out of the 10 s ring, so a
  loop can run indefinitely.
- **Editing while looping.** A successful reload restarts the loop at its start with the new code, so each edit shows
  its consequences on the next pass right away.
- **Comparing iterations.** Each iteration's hashes are compared with the previous iteration's, which gives a
  divergence point for each iteration: "iteration 5 diverged from 4 at frame 1533: Score". Without code changes,
  every iteration must be identical (tested). This doubles as a determinism check.
- **Re-recording inside a loop.** Clicking into the game window during a loop records live input from the cursor to
  the loop's end, replacing that part of the loop's tape. The next iteration replays the new recording. Use this to
  perform the action again and then watch it repeat.
- **Ending a loop.** Press Loop again, Esc, or Head. The loop is cleared and the mode becomes Paused at the cursor (or
  Live for Head).

---

## H5. Sandbox replays and animated replay with real values

### Sandbox

- `RippleRuntime.CreateSandbox(frame)` returns a separate runtime with its own `StateStore`, restored from that frame's
  snapshot. It gets a fresh instance of the **current** compiled program bound to that store.
- It runs without sinks and without tracing overhead, so the live runtime is never touched.
- The sandbox accepts an **observer** that sees each listener run with:
  - the values of the variables it reads, read at the moment it starts;
  - for each variable it writes, the before and after values (for globals) or the changed entities with before and
    after values (for components and events, capped at 64 entries per run with a count of the rest);
  - for per-entity listeners, the entity ids it processed;
  - **deep mode** additionally tags every component write with (listener, entity, component) and records the source
    location of the write (through the generated dispatcher and the existing `EdgeSite` locations).
- A sandbox replay of one frame on the demo stays under **20 ms**.

### Event payloads

At the end of each frame, before events are cleared, the frame's trace keeps references to the emitted event
payloads (up to 256 per event per frame, with a count of the rest). Payloads are immutable, so this is cheap. The
frame detail lists them, and the why chain (H6) uses them.

### Animated replay with real values

This revises EDITOR_SPEC B7 Replay. The **Replay** button in the frame view runs the selected frame in a sandbox with
an observer and animates the result one listener at a time in execution order:

1. read markers arrive carrying a value label;
2. the listener pulses;
3. write markers leave, and each written variable's label shows `before → after`, or `+3 changed` for tables, with
   the entities listed in the tooltip.

Replay controls: play/pause, previous and next listener, and speed. Clicking a listener during the replay opens its
code with the written lines highlighted (from `EdgeSite` locations), and shows the before and after values next to
those lines as inlay hints.

### Values at a past frame

`GET /api/frames/{n}/state?names=` returns values from frame n's snapshot. The Variables tab, hovers and the paused
inlay hints use it whenever the cursor isn't the head.

---

## H6. The why chain

> Removed (DECISIONS D111): the frame panel, the inspector and its change log answer these questions now. Kept for the record.

### Question and answer

You ask: **"Why is *variable* (or *variable*[entity]) what it is at frame *f*?"** The answer is a chain of steps.
Each step says:

- **who:** the listener that last changed the value at or before f, or the runtime (input, spawn, host edit,
  initial value), or nothing ("unchanged since frame N, the oldest in history");
- **when:** the frame, and the position in that frame's execution order;
- **what:** the value before and after, and the source lines that wrote it (from the deep sandbox replay of that
  frame);
- **from:** the variables that listener read in that run, with their values, each with its own "why".

### How a chain is built

1. **Coarse (from traces only).** Search backward through the traces for the last frame w ≤ f where the variable is in
   a listener run's `Changed`. Do this recursively for the listener's reads:
   - a read that changed earlier in frame w, in execution order, points to that writer in frame w;
   - otherwise it points to its last change before w;
   - `Previous(X)` reads point to X's last change at or before w − 1.

   Event reads point to the emitting listener, using the event payloads (H5).
2. **Exact (sandbox).** For each step, re-run frame w in a deep-mode sandbox to fill in values, source lines and, for
   component values, which entity was written and which entities were read. Per-entity chains follow one entity
   ("Position[37] ← Integrate reading Velocity[37] ← BlackHolePull@1490 reading Position[37], BlackHoleMass").
3. **Lazy.** The API returns one step plus its reads. Each read carries a link to request its own step. The client
   expands on demand, so a deep chain never costs more than what's opened.

### Where you can ask

- The context menu of a variable in the graph, the Variables tab, the References tab, and hovers.
- A written-variable label during animated replay.
- The frame detail's changed-variable list.

In each case the question is asked at the cursor frame, or at the replayed or selected frame.

### The Why tab

A new side-panel tab next to Code, References and Variables. It shows the chain as an expandable tree:

- **Root:** the question.
- **Each step:** a row like `Lives 3 → 2 · LoseLife · frame 1797 (#14)`, with the writing source line under it.
- **The step's reads:** child rows, each expandable into its own step.

Interactions:

- Hovering a step highlights its listener and edges in the graph.
- Clicking a step seeks to that frame (H2) and opens the code at the written line.
- **Show path** draws the whole expanded chain on the graph as one highlighted path, with frame numbers on the edges.
- **Replay chain** animates the path step by step, using H5's animation and jumping frames where the chain does.

### API

- `POST /api/why` with `{ variable, frame, entity? }` → `{ step }`.
- A step: `{ id, variable, entity?, frame, order?, by: { kind: "listener" | "input" | "spawn" | "hostEdit" | "initial" | "beforeHistory", name? }, before, after, lines: [{ fragment, line, text }], reads: [{ variable, entity?, value, why: { variable, frame, entity? } }] }`.

---

## H7. API summary

Changes to `POST /api/control` (all reply `{ mode, cursor, head, speed, loop }`):

| Action | Body |
|---|---|
| existing | `pause`, `resume`, `step` (resume = play) |
| `stepBack` | — |
| `seek` | `{ frame }` |
| `head` | jump to the head and go Live |
| `speed` | `{ scale: 8 | 4 | 2 | 1 | 0.5 | 0.25 | 0.1 }` |
| `loop` | `{ from, to }`, or `{}` for the whole saved timeline |
| `loopOff` | — |

New routes:

- `GET /api/history`: oldest, head, cursor, mode, speed, loop, cut, divergence, and per-frame
  `{ frame, durationMs, codeVersion, stale, diverged }`.
- `GET /api/frames/{n}/state?names=`: values at frame n.
- `POST /api/frames/{n}/replay`: the sandbox replay steps for one frame (H5).
- `POST /api/why` (H6).

`WS /api/live` adds `mode`, `cursor`, `head`, `speed`, `loop` and `divergence` to each message.

Picking from outside, and game servers that follow the history:

- `POST /api/select { entity }`: a host (for example a game's debug camera) picks an entity. `WS /api/live` carries
  the latest pick as `selection: { seq, entity }`, and every open page inspects the entity when `seq` is new. The entity
  inspector lists the code that changes and reads its per-entity variables.
- A Ripple.Net game server sends clients the frame on screen, not only live frames: when the editor pauses, steps,
  seeks or plays back, every frame the cursor moves to goes out. Each globals message starts with
  `$clock: { cursor, head, mode, speed, deltaTime }`, so clients can tell time ran, stood still or jumped. Client
  actions sent while the program is not live are dropped (the past replays its own inputs).

---

## H8. Out of scope

- Picking entities by clicking the game window (a click means take-over).
- Onion skins.
- Probes.
- Forward "where did this go" tracing.
- Saving tapes or repros to files.
- History longer than 10 s, except pinned loops.
- History that survives a restart of the tool.
- Comparing more than the current and previous timeline.
- Editing from the game window.

---

## H9. Milestones

**H1 — Chaos and RunSeed.** Built-ins, `ChaosKey`, the hash, `RunSeed`, RP023 with its quick fix, the RP015 changes,
RP024 with its quick fix, removal of `Rng`/`--seed`, demo conversion. Tests:
- fixed expected outputs for `Chaos` with each key type, including `-0.0f` and NaN;
- `Chaos` is allowed in helpers;
- RP023 on each random built-in, and the fix removes it (with an `Entity` never proposed);
- `Guid.NewGuid`, `HashCode` and `GetHashCode()` rejected;
- RP024 on `ImmutableHashSet<string>` iteration but not `ImmutableHashSet<int>`, and the fix switches to the
  `Sorted` variant;
- `RunSeed` constant across frames and reloads, set by `--run-seed`, and recorded;
- the demo tests pass with `--run-seed`.

**H2 — Snapshots, tape, cursor.** History records, shallow snapshots (including the `ComponentTable` change),
restore through the bind path, hashes, RP102, Seek, Step back, `GET /api/history`, `seek`/`stepBack`/`head`.
Tests:
- restore at k then run to n gives the same dump as a straight run, on the demo with a scripted input;
- one test per hidden-state item (pressed/released keys, `_carryOver` from a host edit, a `Previous` snapshot,
  `NextId`, `_runAllGlobals` after a reload);
- step back then step forward reproduces the hash;
- restoring a snapshot from before a record shape change migrates the values;
- the budget test.

**H3 — Playback, time scale, take-over.** Modes, the `Advance` accumulator, the end of recording, take-over, the
window overlay, the transport bar, the scrubbable strip, past values in the Variables tab and hovers. Tests:
- the state after N frames is equal at 1× and ¼×;
- playback from k with unchanged code reproduces every recorded hash;
- take-over drops records after the cursor and records new input;
- playback pauses at the end of the tape.

**H4 — New code, divergence, loops.** Reload behind the head, stale frames, the old timeline, divergence, loops with
pinning, iteration comparison, re-recording inside a loop. Tests:
- changing thrust while scrubbed back to k and replaying gives a divergence at the first frame with thrust input,
  naming `Velocity`;
- a cosmetic change (a sink) gives no divergence;
- ten loop iterations without changes are identical;
- a reload during a loop restarts at the loop start with the new code;
- a loop survives longer than 10 s;
- re-recording replaces the loop's tape from the click.

**H5 — Sandbox and animated replay.** `CreateSandbox`, observers, deep mode, event payloads, the replay route,
animated replay with values, values at past frames. Tests:
- a sandbox replay leaves the live runtime's hash unchanged;
- on the demo's hit frame (as in TraceTests), the replay shows `Score` before and after and lists the
  `AsteroidHit` payload;
- deep mode attributes a `Position` write to `Integrate` and the right entity, with its line;
- the 20 ms budget.

**H6 — The why chain.** The coarse chain, exact steps, laziness, the Why tab, Show path, Replay chain, entry points.
Tests:
- on the hit frame, `Score` → `ScoreOnHit` → `AsteroidHits` → `BulletHits` with the right frames and lines;
- a `Previous` read points to the frame before;
- a per-entity chain for `Position[e]` crosses `Integrate` → `Velocity[e]` → its writer;
- a variable unchanged since before the history returns `beforeHistory`;
- an input-driven change ends at `input` with the keys.

Verify in a browser against the running demo, with screenshots:
- scrub back 3 s with the game window following;
- step backward and forward;
- play at ¼×;
- change thrust while scrubbed back and see the divergence marker;
- loop a shot at an asteroid while changing the split speed, seeing the pieces change each pass;
- ask why `Score` is what it is and expand the chain to the bullet's position;
- replay the hit frame with values.
