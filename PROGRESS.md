# Progress

Milestones from SPEC.md section 9. Each one ends with a passing `dotnet build` and `dotnet test`.
Deviations and judgment calls are recorded in [DECISIONS.md](DECISIONS.md).

Current state: **all milestones done**, including the editor overhaul (N1–N5); 164 tests passing.

## M1 — Analyzer and graph ✅
- [x] Fragment loader: flat directory, one declaration per file, file name must match (RP001–RP003)
- [x] Declaration classification by shape: global, component, event, record/struct/enum, const, global listener, per-entity listener, helper
- [x] Rules of section 4: immutable state types (RP008), record members (RP009), helper purity (RP011),
      per-entity parameters (RP012), drawing only in sinks (RP013), disallowed constructs (RP006) and APIs (RP015),
      table aliasing (RP016), reserved names (RP017), `Previous` usage (RP019), listener calls (RP020), initializers (RP022)
- [x] Read/write/previous-read extraction from `IOperation` (assignments, compound, `++`, struct members, `ref`/`out`,
      indexers, `Has`/`TryGet`/`Remove`, `foreach`, LINQ, `Emit`, `Spawn`/`Destroy`, lambdas, local functions)
- [x] Topological order with name tie-break, cycle errors with explanation and a `Previous` suggestion (RP014), multi-writer warnings (RP010)
- [x] `ripple graph <dir> [--json]`, `ripple check <dir>`
- [x] Tests: `AnalyzerTests` (78 cases, one fixture per rule)

## M2 — Runtime core (headless) ✅
- [x] `StateStore` in the host; globals rewritten to ref-returning properties over host-owned boxes
- [x] In-memory Roslyn compilation, collectible `AssemblyLoadContext`
- [x] Scheduler: topological order, reactive triggering of global listeners, change detection by `Equals`
- [x] Seeded RNG
- [x] Tests: `RuntimeCoreTests` (order, skip when unchanged, equal-value writes, determinism, listener errors)

## M3 — Entities and events ✅
- [x] Component tables, generated per-entity dispatchers (`ref`/`in`/`[Previous]` parameters, leading `Entity`)
- [x] Buffered `Spawn`/`Destroy`, applied at end of frame
- [x] Events, cleared at end of frame
- [x] `Previous` snapshots for globals, components and events (only for variables read through `Previous`)
- [x] Tests: `EntityEventTests` (spawn visible next frame, destroy at end of frame, events clear, Previous, triggering)

## M4 — Raylib host ✅
- [x] Window, keyboard mapping, sinks inside `BeginDrawing`/`EndDrawing`
- [x] Scripted input (`--input script.json`), state dumps (`--dump-state`), screenshots (`--screenshot-every`, `--screenshot-dir`)
- [x] `ripple run` windowed and `--headless --frames N`
- [x] Tests: `HostTests` (sink phase with a recording renderer, headless CLI run, check/graph CLI)
- [x] Verified visually from screenshots of windowed runs

## M5 — Demo game ✅
- [x] `demo/asteroids`: 48 fragments, playable (arrows + Space, Enter restarts)
- [x] Every feature in the coverage table appears in the graph; no errors; exactly five multi-writer warnings
- [x] Tests: `DemoTests` (graph coverage, removing `Previous` creates a cycle, thrust + wrap, shooting + splitting,
      crashing → game over → restart, wave progression, bullet expiry, same seed + script → identical dump)
- [x] Screenshots inspected (ship, bullets, split asteroids, HUD)

## M6 — Hot reload ✅
- [x] File watching with debounce; unchanged directories are not recompiled
- [x] Swap at the next frame boundary; state preserved, including migration of record/enum values to the new assembly's types
- [x] New variables initialized, removed ones dropped, retyped ones reinitialized with warning RP018
- [x] Compile errors and failing initializers keep the old code running (RP101)
- [x] Tests: `HotReloadTests` (thrust change mid-run with score/entities preserved, compile error recovery, rule violations,
      record shape change, add/remove/retype variables, failing initializer, file watcher)

## M7 — Editor ✅
- [x] Backend: `GET /api/graph`, `GET/PUT/POST/DELETE /api/fragments`, `GET /api/values`, `WS /api/live` (10 Hz)
- [x] 1. Search and pin
- [x] 2. Focus view (writers left, readers right); Clear shows the whole graph
- [x] 3. Inline editing in Monaco; Ctrl+S saves; compile errors shown inline while the game keeps running
- [x] 4. Live overlay: values on pinned/visible variables, listeners flash when they run
- [x] 5. Visual encoding: shapes per kind, multi-writer badge, dashed previous-reads, faint spawn-initialization writes, red nodes for fragments with errors
- [x] After every reload (editor save or edit on disk) the graph refreshes: new connections glow green, removed ones linger as red dashed ghosts, the saved function is expanded, a toast summarizes the change, and the open fragment picks up on-disk edits (never overwriting unsaved changes)
- [-] 6. Saved lenses: built, then removed on request (see D26)
- [-] 7. (Stretch) Suggested groupings: built, then removed with lenses (D26)
- [x] Tests: `EditorTests` (API, fragment editing with hot reload, errors, create/delete, WebSocket stream)
- [x] Page verified in a browser against the running demo: pinning, expansion, editing, error markers

## Editor overhaul ([EDITOR_SPEC.md](EDITOR_SPEC.md))

### N1 — Cleanup ✅
- [x] One Clear button (the old Show all): unpins, collapses, shows the whole graph; the initial view is the whole graph
- [x] Lenses, Save/Delete lens, Suggest and the Louvain code removed; `/api/lenses` is gone (404); leftover `.lenses.json` files are ignored
- [x] Tests: lens endpoints 404 and a leftover lens file is tolerated; the page has a single Clear and no lens controls

### N2 — Access locations, References, Variables ✅
- [x] `locations` (fragment, line, column, trimmed text) on every read, write, previous-read and call edge; spawn-init lines tagged
- [x] Tests: `LocationTests`, one per access form (assignment, compound, `++`, struct member, `ref`/`out`, indexer, `foreach`, LINQ, `Emit`, spawn initialization, lambdas and local functions, `Previous` calls and parameters, helper calls), plus every edge in the demo has locations
- [x] References tab (lines grouped by function, tagged read/write/previous/spawn-init; click opens the line; click an edge for just its lines)
- [x] Variables tab (filterable, sortable; live value, changes/s, writers, readers; click pins)

### N3 — Trace, pause, step ✅
- [x] Ring buffer of the last 600 frame traces (listener order, duration, entities, per-listener changes; sink phase; end-of-frame counts)
- [x] `RippleRuntime.Pause/Resume/Step/Advance`; both hosts (window, headless) advance through `Advance`
- [x] `POST /api/control`, `GET /api/frames`, `GET /api/frames/{n}`; live messages carry runs, durations, changes per (listener, variable), variable changes, entities, frame durations, aggregates, paused
- [x] Tests: `TraceTests` (order matches the analyzer, per-listener attribution, the demo's hit frame, buffer size, paused programs do not advance, stepping N = running N, reload while paused applies on step, overhead) and `EditorTests` (control, frames, live message fields)
- [x] Trace overhead measured and recorded (D29)

### N4 — Renderer and live activity ✅
- [x] Custom SVG renderer on dagre (left to right), pan/zoom/pinch, Fit and Tidy; Cytoscape removed
- [x] Stable positions per view across re-renders and reloads; new nodes placed around existing ones
- [x] Node shapes by kind in neutral tones; hue only for activity; multi-writer and error badges; dashed previous-reads; faint spawn-init writes; reload glow/ghosts
- [x] Heat (2 s window, cool to hot), pulses for rare activity capped at 3 Hz, live labels, read rings / write dots / muted previous rings along edges (one in flight per edge), tooltips, reduced motion
- [x] One `requestAnimationFrame` loop; markers placed along precomputed path samples
- [x] Verified in a browser against the running demo (see D34): steady heat on `Integrate` (0 pulses), one pulse on `ScoreOnHit` per hit, write markers into `Score`, read markers out of `Velocity`, reduced-motion mode, at most 2 pulses per second on any element

### N5 — Timeline and frame view ✅
- [x] Pause/Resume (F8), Step (F10), frame number and PAUSED badge
- [x] Frame strip (600 frames, colored against 16.7 ms), click to select a frame
- [x] Frame detail in execution order with sink and end-of-frame segments; hover highlights, click opens code
- [x] Frame view (ran vs dimmed, changed edges in the write color, reads in the read color), Replay one listener at a time, Live
- [x] Verified in a browser: the hit frame 1797 shows `BulletHits` before `ScoreOnHit` in the detail, `BulletHits → AsteroidHits` highlighted in the frame view, and Replay visits the listeners in trace order (reads, pulse, writes)

### Flow view revisions ✅
- [x] Variables and Functions toggles (functions joined by variable lines, variables joined by function lines, or both); no duplicated blocks, data may loop back (D37)
- [x] Backward lines round and glowing blue; forward lines square with one turn before the target (D38)
- [x] Pulses at frame rate from a per-frame timeline in each live message (D39)
- [x] Selection-centered navigation with degree zoom and an auto-fitting camera; pins and the Graph view removed (D40)
- [x] Verified in a browser: all three modes render with every node on screen and one inspect ring; every-frame pathways fire about 60 times per second
- [x] Cable routing: one trunk per port, shared lanes, crossing-minimized channel order, return trays (D38); 1,019 → 792 crossings on the densest demo view
- [x] Distinct warm colors for forward cables and distinct cool colors for backward cables; glow keeps the hue (D39)
- [x] Zoom by a window of 3, 5, 7 ... program-wide columns around the selection instead of degrees of separation (D40)
- [x] One port per line on every node in all three views (D38)
- [x] No zoom-out limit; zooming in past 3 columns narrows to 2° then 1° around the selection; out-of-view counts are the top port of each side (D40)
- [x] Pins: pinned nodes stay on screen, the window slides to fit them, zoom-in that would drop one is refused (D41)
- [x] Degrees of separation follow control flow: forward for downstream, backward for upstream, never mixed (D42); right-click pins (D41)
- [x] Columns are degrees: N degrees = 2N + 1 columns, upstream left, downstream right (D43)
- [x] Pins show their own upstream and downstream to the current degree (D43)
- [x] Only lines that are steps of the degree count are drawn; every line runs one column right (D44)
- [x] Pins draw all of their own degree steps (D44)
- [x] Zooming out past the widest degree shows the whole graph with every connection; Clear goes there (D45)
- [x] Insert panel for new code (eight kinds, live preview, per-entity component params); zoom buttons removed (D46)
- [x] Demo: black hole in the center (gravity, event horizon, drawing); ship respawns beside it; 5 new tests (D47)
- [x] Variables view draws functions as lines (read variable → written variable), no junction nodes (D48)

## Code intelligence (CODE_EDITING_SPEC.md)

### L1 — Language service and completion ✅
- [x] `Ripple.Language` (Features/Workspaces 5.9.0), workspace mirroring the analyzer's wrapper, CRLF-safe position mapping (D49)
- [x] Shared rule tables `ApiRules`, `ConstructRules`, `TypeRules.IsImmutable` (D50)
- [x] `completion` with Ripple's rules, `completion/resolve`, `signature`, built-in XML docs, warm-up (D51, D52)
- [x] Client providers; declaration templates shared with the Insert panel
- [x] Tests: mapping with CRLF, `Sco` → `Score` as a global, buffer-only locals, helper context, RP015 APIs and RP006 keywords never offered, listeners not offered, `Previous(` offers only variables, RP008 demotion, per-entity parameters, signature help (positional, named, helper, record), budgets; route shapes, 400/404, no request writes or reloads

### L2 — Hover, live diagnostics, graph preview ✅
- [x] `hover` with live state; `check`; `RippleDiagnostic` end positions; preview strip; ghost edges (D52, D53)
- [x] Tests: hovering `Score` and `Integrate`, a second writer (RP010 + `newMultiWriters`), a cycle (RP014 + `newCycles`) without touching disk, an unchanged buffer's empty delta, real end positions

### L3 — Navigation and semantic colors ✅
- [x] `definition` (+ editor opener), `references` (References tab for variables, peek otherwise), `tokens` (+ themes), quick-open (Ctrl+P), Show in Graph (Alt+G), summary lines, paused values
- [x] Tests: definition of a helper call, references to a record member across fragments, tokens for `Score +=` (write) and `Previous(Score)` (previous)

### L4 — Rename, quick fixes, formatting ✅
- [x] `rename/prepare`, `rename` (with component parameters), `ProgramHost.Reload(renames)`, atomic writes (D54)
- [x] `codeActions`, `codeActions/apply`: cycle, mutable type, file name (both), extra declaration, reserved name, unknown name (D55)
- [x] `format`, format on save
- [x] Tests: renaming `Score` during a headless run keeps 77 and renames `Score.cs`; collision, reserved and invalid names refused with nothing written; renaming a component renames its parameters; every fix applied to its fixture removes the diagnostic and adds none; formatting every demo fragment leaves the graph unchanged

### L5 — Extract helper and verification ✅
- [x] Extract helper (`DeltaTime` becomes a `deltaTime` parameter; the result analyzes cleanly)
- [x] README and PROGRESS updated; budgets and size recorded (D57)
- [x] Verified in a browser (D57): completion with a live entity count, RP010 and the strip in under half a second without a reload, renaming `Score` while playing keeps the score, the RP014 quick fix breaks the cycle

## History, replay and the why chain (HISTORY_SPEC.md)

### H1 — Chaos and RunSeed ✅
- [x] `Chaos`, `ChaosRange`, `ChaosDirection`, `ChaosKey`, the fixed hash; built-in docs on choosing keys (D58)
- [x] `RunSeed` (windowed random, headless 0, `--run-seed`); `Rng`, `RuntimeOptions.Seed` and `--seed` removed (D60)
- [x] RP023 with the Use Chaos fix; RP015 bans `GetHashCode()`, `HashCode`, `Guid.NewGuid`; RP024 with the Sorted fix (D59)
- [x] Demo: `StartWave` and `SplitAsteroids` use chaos; new `RoundStart`
- [x] Tests: fixed outputs per key type (incl. -0 and NaN), chaos in helpers, RP023 and its fix (never an Entity), banned APIs, RP024 on string sets but not int sets and its fix, RunSeed constant across frames and reloads and from the CLI, the demo's waves per seed

### H2 — Snapshots, tape, cursor ✅
- [x] Frame records, shallow snapshots, the immutable `ComponentTable` (D61, D62), restore through the bind path, per-variable hashes, RP102 (D63, D64)
- [x] Seek, step back, `GET /api/history`, `seek` / `stepBack` / `head` / `oldest`, `GET /api/frames/{n}/state`
- [x] Tests: restore at k then run to n equals a straight run; hidden state (pressed/released keys, carry-over from a host edit and from spawns, Previous, NextId, run-all after a reload); step back then forward reproduces the hashes; a pre-shape-change snapshot migrates; RP102 on real nondeterminism; the budget (D63)

### H3 — Playback, time scale, take-over ✅
- [x] Modes, the tick accumulator (D65), end of recording, take-over (D67), the window overlay, immediate steps behind the head (D66)
- [x] Transport bar and keys, the strip as a scrubber, values at the cursor ("Values at frame N") (D70)
- [x] Tests: equal state after N frames at 1× and ¼×; playback reproduces every hash and stops at the end; take-over cuts and records new input; status lines

### H4 — New code, divergence, loops ✅
- [x] Reload behind the head swaps in at the cursor; stale frames; the old timeline; divergence; loops with pinning, iteration comparison and re-recording
- [x] Tests: thrust change diverges at the first thrust frame naming Velocity; a sink change does not diverge; seeking forward recomputes; ten identical loop passes; a reload during a loop restarts it with the new code; a loop outlives the history; re-recording replaces the loop's tape; a host edit behind the head makes the rest stale

### H5 — Sandbox and animated replay ✅
- [x] `CreateSandbox`, `ReplayFrame` with observers, deep mode (D68), event payloads in traces, `POST /api/frames/{n}/replay`, animated replay with values, clicking a listener marks its written lines
- [x] Tests: the live runtime is untouched; the hit frame shows Score 0 → 20 and the AsteroidHit payload; deep mode attributes a Position write to Integrate with its entity and line; under 20 ms

### H6 — The why chain (removed, D111)
- [x] Steps from snapshots plus deep replays (D69), lazy expansion, `POST /api/why`, the Why tab, Show path, Replay chain, entry points (D70)
- [x] Tests: Score → ScoreOnHit → AsteroidHits → BulletHits → the bullet's Position → Integrate; a Previous read points to the frame before; a per-entity chain follows one entity; beforeHistory and initial; input with the keys; host edits
- [x] Verified in a browser with window captures (D72)

## Functions and variables (TRIGGERS_SPEC.md)

### F1 — Analyzer ✅
- [x] Two node kinds and the badges; `onSet`, `onChange`, `read`, `write` (set/add mark), `spawnInit`, deferred edges
- [x] Trigger parameter forms, component triggers with `Entity`, RP025–RP027, RP035; world inputs and `Screen`
- [x] Set/add classification (D77); trigger-only ordering; feedback loops deferred by most loops broken, ties by name (RP030); static set conflicts (RP029)
- [x] RP031 (Previous), RP032 (Event), RP033 (Keys), RP034 (by-ref writes)
- [x] Tests: every rule and error, set vs add per operator and for non-additive types, a three-function loop with a deterministic deferred edge, many setters of a happenings-only variable, two setters of a read variable on the same per-frame trigger

### F2 — Runtime ✅
- [x] Instants, start snapshot, own writes, happenings, settling, conflicts (RP103), deferred delivery, coming into existence, world inputs, `Screen` (D76–D82)
- [x] Tests: two `+= 100` → two on-set runs and one on-change 0 → 200; same value fires on set only; 3 → 4 → 3 does not change; reads vs trigger parameters; reversed tiebreak (D81); spawned components fire next instant; first-instant initializers once and reloads do not refire; same seed and input give identical state

### F3 — Demo ✅
- [x] Migrated (D84): triggers everywhere, `Hit` and `Crash` components, Integrate merged with WrapScreen, adds, the HUD on change, no Previous or ordering comments
- [x] No analyzer diagnostics; no set conflicts in a scripted 600-frame run; demo tests updated where timing changed (D84)

### F4 — Editor ✅
- [x] Graph (D86): heavy/beaded/thin/dashed edges, `=`/`+` marks, three-sided variables, control flow over triggers and writes, grouping of `DeltaTime`/`Time`/`Screen`
- [x] Live pulses per happening and per change; frame detail by trigger depth; references tags; hovers; quick fixes (D87)
- [x] Verified in a browser: `Score` with `Restart (=)` and `ScoreOnHit (+)` on the left and `BuildHud` on change on the right; `KeySpace → FireBullets` heavy, pulsing on every press and release; `Hit → ScoreOnHit` beaded, pulsing once per hit

### F5 — History and Why ✅
- [x] Traces with happenings, invocations and depth, settled values and contributions, conflicts, deliveries; `GET /api/frames/{n}/trace`; Why from traces (D83)
- [x] Tests: the trace records happenings, contributions and conflicts; Why on `Score` after two hits in one instant lists both contributions and the happenings that invoked them
- [x] Verified in a browser: Score ← ScoreOnHit (+50) ← the `Hit` write by BulletHits ← the world's `DeltaTime` write

## Variables, definitions, reactions (REACTIONS_SPEC.md)

### M1 — Analyzer ✅
- [x] Definitions (global, per-entity, additive parts), reactions with one trigger, keys and one block per key, `Next`, world variables, set/add, cause-edge schedule, loop errors with per-link fixes, definition loops, conflict warnings, graph JSON (variable/reaction; trigger/next/defines/read/write/spawnInit), derived groups (D88, D89, D94)
- [x] Tests: a fixture per rule and error, including every case the spec lists

### M2 — Runtime ✅
- [x] Settled definitions, additive sums, `Next` delivery, coming into existence, `Screen` as a definition, definitions kept fresh after spawns and host edits (D91, D92)
- [x] Tests: the spec's list (definition vs start-of-instant reads, same-instant triggering, two `+= 100`, `Next` one instant later and a self-toggling loop, reversed tiebreaks, first-instant and spawn rules, same seed and script)

### M3 — Demo ✅
- [x] Migrated: definitions for GameOver, CanFire, FieldClear, ShipMissing, Radius, Invulnerable, ScoreText, WaveText, BlackHoles; Screen in five parts; reactions by key; the black hole from wave 2 by a reaction to `Wave`; one commented `Next` (D91)
- [x] No analyzer diagnostics; no set conflicts in the scripted run; demo tests updated (D98)

### M4 — Graph and legend ✅
- [x] Stacks, heavy/thin/dashed lines, defines edges, hidden spawn-init, labels, seven-entry legend behind "?", inputs leftmost and `Screen` rightmost, fold/expand groups (D95)
- [x] Verified in a browser: legend entries; `Position` and the movement reaction as stacks; `GameOver` with a heavy edge from `Lives`; the `BlackHole` group folded into one node (18 lines) and expanded; inputs in column 0 and `Screen` in the last

### M5 — Editor and history ✅
- [x] Language workspace mirrors the analyzer (D88); hovers for trigger forms and defined variables; references tags; create code from the graph; quick fixes (D96); files follow keys (D90); Why through definitions and `Next` (D97); `Next` pulse; labels everywhere
- [x] Verified in a browser: right-click `CanFire` → "React to changes" opened the existing `on CanFire`; the loop fix and the merge fix offered on edited buffers; Why on `GameOver` says "GameOver is false because Lives is 3"; the `Next` pulse waits halfway (D99)
- [x] 294 tests pass
