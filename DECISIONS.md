# Decisions and deviations from the spec

Places where the spec was ambiguous or where I chose differently, with the reasoning. The rule of thumb
from section 10: pick the simplest option consistent with "all organization comes from variable connections".

## Toolchain structure

**D1. An extra project, `Ripple.Builtins`.** Compiled programs must reference the built-in types (`Entity`,
`Component<T>`, `Event<T>`, `InputState`, `Key`, `Color`, the drawing and RNG functions). They need to live in
a small assembly that the analyzer, the compiler and every collectible program assembly share. Putting them
in `Ripple.Core` would make each program reference Roslyn; putting them in `Ripple.Runtime` would make the
analyzer depend on Raylib. The other projects are as specified.

**D2. .NET 10.** The spec says ".NET 8 (or latest LTS available)". .NET 10 is the current LTS.

## Language

**D3. `RippleProgram` is an instance class deriving from `ProgramBase`.** Fragments are wrapped in
`partial class RippleProgram`, which derives from `Ripple.Builtins.ProgramBase`. The built-ins (`Time`, `Spawn`,
`DrawLine`, `Previous`...) are protected members of the base class. This means user code needs no `static`
modifiers (which the spec disallows anyway) and the analyzer can parse fragments without rewriting them first.
The spec mentions a `static partial class`; the observable language is the same.

**D4. Allowed declaration kinds.** Besides globals, components, events, records, listeners and helpers:
- `enum` declarations (needed for `AsteroidSize`), and plain `struct`s with fields, properties and constructors
  only (section 4.1 mentions structs as valid state types).
- `const` fields as named constants. They are not variables: they never change, so they have no graph node.

**D5. Global initializers may be any expression that reads no variables.** The spec says "a constant expression
or a call to a pure helper with constant arguments". That rules out `ImmutableList<int>.Empty`,
`new Vector2(1, 2)` or `Vector2.Zero`. The rule I enforce (RP022) is the one the spec's reasoning is about:
initializers must not read variables or built-ins and must not spawn, destroy or draw. `RandomFloat()` is
allowed (it is deterministic under a seed).

**D6. Component tables and events cannot be aliased (RP016).** `var p = Position;` or passing `Position` to a
helper would hide reads and writes from the graph (a helper could write through the table). Tables and events
may only be used through their indexer, `Has`, `TryGet`, `Remove`, `Emit`, `Count`, `foreach`, or as the source
of a LINQ query (a read).

**D7. Disallowed APIs** (RP015): `System.IO`, `System.Net`, `System.Threading`, `System.Reflection`,
`System.Diagnostics`, interop, `System.Random`, `Console`, `Environment`, `Type`/`GetType()`, and also
`DateTime`/`DateTimeOffset`. Reading the wall clock would break "same seed + same input = same run", so it
counts as I/O.

**D8. `Previous` works for events.** `Previous(AsteroidHits)` is last frame's events. The spec only lists
globals and components, but events are variables too, and treating them uniformly is the simplest rule.

**D9. Per-entity listener classification.** A `void` method whose parameters are all `ref`/`in` (after an
optional leading `Entity`) is a per-entity listener if every parameter names a component. If none do, it is
a helper (e.g. `void Bump(ref int x)`). If only some do, it is an error (RP012), because it is almost
certainly a typo.

## Graph and ordering

**D10. Two listeners that both read and write X impose no order on each other through X.** Section 5.2 says "a
writer of X must run before every reader of X". Two read-modify-write listeners on the same variable (the
demo's `Integrate` and `WrapScreen`, both `ref Vector2 Position`, both required by the spec) would then always
form a cycle. Rule: an edge W→R for variable X is dropped when both W and R read and write X. A
write-only writer still runs before all readers (`Restart` runs before `ScoreOnHit`). Such variables always
carry the multi-writer warning, and the tie is broken by the rest of the graph and then by name, as for any
other tie.

**D11. Writes that initialize a just-spawned entity neither order listeners nor count as owning the variable.**
A spawned entity does not appear in any query, `foreach` or `Count` until the next frame (D17), so the only way
another listener could see its component values this frame is by learning its id. The analyzer recognizes
`var e = Spawn(); Position[e] = ...` and checks that the id stays private to the listener: every use of `e` must be
a component index, `Has`/`TryGet`/`Remove`, or `Destroy(e)`. If it escapes (emitted in an event, stored in a
variable, passed to a helper, or the local is reassigned), the writes are ordinary writes. Private initialization
writes:
- create **no ordering edges**. Otherwise every spawner would have to run before every reader of every
  component it initializes, which manufactures cycles that do not exist (the first version of the demo needed
  four extra `Previous` calls for exactly this reason);
- do not count toward the multi-writer warning;
- still appear in the graph as `write` edges, marked `"spawnInit": true` and drawn faintly in the editor.

If a listener both initializes a new entity's `Velocity` and really writes some other entity's `Velocity`, the
real write wins and orders normally.

**D12. Extra graph JSON fields.** The schema is as specified, plus: `"call"` edges (listener/helper → helper,
not used for ordering) so the editor can show helpers; `perEntity` and `multiWriter` flags on nodes; a
`fragment` name on nodes; `spawnInit` on edges; and a `fragments` list that includes records, enums and
constants, which are not graph nodes. Built-in variables appear as nodes only when something uses them. `Spawn`
and `Destroy` write the built-in `Entities`. Nothing reads it (structural changes become visible through the
component tables).

## Runtime

**D13. Triggering: "self-edges are ignored" means a listener is not re-triggered by its own writes.** It
*is* triggered when another listener, the runtime, or an end-of-frame spawn/destroy changes a variable it
reads, even if it also writes that variable. Without this, `StartWave` (which reads and writes `AsteroidSize`)
could never notice that the last asteroid was destroyed. The runtime tracks who changed each variable during
the frame.

**D14. "Changed" for component tables means a value actually changed.** The spec says tables count as
changed "on any write"; I apply the same `Equals` test as for globals (a per-table version counter is bumped
only by writes that change a value, removals, and spawns/destroys). This makes per-entity listeners that rewrite
the same value (e.g. clamping) not wake every global reader. Events count as changed when something was emitted.

**D15. `Time`, `DeltaTime` and `FrameCount` count as changed every frame.** The runtime uses a fixed timestep
(1/60 s) for determinism, so `DeltaTime` never changes by value. The spec says listeners that read it should
effectively run every frame, so these three built-ins are always marked changed. `Keys` is changed only when
the input actually differs.

**D16. End-of-frame order.** The spec lists "snapshot Previous, clear events, apply spawns/destroys". I apply
structural changes *first*, then snapshot, then clear events. That way, entities spawned last frame are present
in `Previous(Position)` this frame (otherwise `Previous(Position)[e]` throws for one frame after every spawn).
Events are snapshotted before they are cleared, for `Previous(Events)`.

**D17. Structural buffering applies to spawns and destroys only.** Writing a component of an existing, live
entity (including adding a new component to it) and `Remove` take effect immediately. A just-spawned entity's
component values can be read back through the indexer and `Has` in the same frame (read-your-writes), but it
does not appear in `foreach`, `Count` or per-entity listener queries until next frame.

**D18. Sinks run every frame** in the draw phase (when there is a renderer) and never headless. The host clears
the screen to black before the sinks run; `ClearBackground` is still available to sinks.

**D19. State lives in host-owned boxes.** A global `int Score = 0;` is rewritten to the ref-returning property
`ref int Score => ref __g_Score.Value;`, backed by a `StrongBox<int>` owned by the host's `StateStore`. Every
access form keeps working unchanged: assignment, `+=`, `++`, `ref` arguments, struct member writes like
`ShipPos.X = 3`. Change detection compares each written variable before and after its listener runs. The
alternative, rewriting every access site, is more code and more fragile. `Previous(X)` is rewritten to a
generated accessor over the snapshot.

**D20. Hot reload type identity.** Each reload loads a new assembly, so record/enum types are new CLR types
even when unchanged. On bind, values whose declared type name is unchanged are migrated field by field (by
name; new fields get defaults) into the new types, including inside immutable collections. A declared type
name that changed (e.g. `int` → `long`) reinitializes the variable with warning RP018. If binding the new
program throws (e.g. an initializer fails), the old program is re-attached and keeps running (RP101).
After a swap, every global listener runs once (as on frame 0), and `Previous` snapshots are retaken.

**D21. Listener exceptions** are reported once per listener as RP100 (with the fragment and line) and the frame
continues. Tests can opt into rethrowing.

**D22. Debug/host API.** Tests, the CLI and the editor read and patch state between frames
(`SetGlobal`, `SetComponentJson`, `SpawnNow`, `DestroyNow`, ...). These edits take effect immediately, count as
changes for the next frame, and refresh the `Previous` snapshot of the variables they touch.

**D23. Own PRNG.** `RandomFloat` uses a small xorshift generator rather than `System.Random`, so a seed means
the same sequence on every .NET version.

**D24. Screenshots** use `LoadImageFromScreen` + `ExportImage` after flushing Raylib's render batch, instead of
`TakeScreenshot`, which ignores directories in the file name.

## Demo

**D25. Where the demo uses `Previous`.**
- `AsteroidBounce` reads `Previous(Position)`, the cycle break the spec requires: it writes `Velocity`, which
  `Integrate` reads to write `Position`.
- `FireBullets` starts the bullet at `Previous(Position)` of the ship. This is a real cycle introduced by the
  recoil: firing writes the ship's `Velocity` (read by `Integrate`) and reads the ship's `Position` (written by
  `Integrate`). Without the recoil it could read the current position.

Everything else reacts within the same frame: `SplitAsteroids` reads this frame's `AsteroidHits`, `SpawnShip`
reads `GameOver`, and `StartWave` simply waits until no asteroids are left (pieces split off in the hit frame are
already live in the next one). `Restart` decides on `Lives`, not `GameOver`: `GameOver` is derived from `Lives` by
`UpdateGameOver`, so reading it while writing `Lives` would be a genuine cycle.

The demo has exactly five multi-writer warnings: `Score` (as the spec requires), `Lives`, `Wave` (also reset
by `Restart`), `Position` (`Integrate` and `WrapScreen`) and `Velocity` (`ShipControl` and `AsteroidBounce`).

## Editor overhaul (EDITOR_SPEC.md)

**D26. Lenses were removed on request** (EDITOR_SPEC A2), together with Suggest and its Louvain grouping. They may
come back later. The spec says git history keeps the old implementation, but this folder is not a git repository,
so no copy remains; it would have to be rewritten. Leftover `.lenses.json` files are ignored: they are dotfiles,
so neither the fragment loader nor the file watcher looks at them. Unknown `/api/...` routes now answer 404 for
every HTTP method, so `PUT /api/lenses` is a 404 rather than a 405 from the static-file route.

**D27. Clear and the initial view.** With nothing pinned the editor shows the whole graph; pinning narrows it to the
focus view. Clear is a one-shot reset to that state. Node expansion (used to reveal what a save changed) only
applies while something is pinned.

**D28. Access locations.** Every `read`, `write`, `previousRead` and `call` edge has `locations` (fragment, 1-based
line and column, trimmed source line), collected in the same `IOperation` walk that classifies the access.
A compound write such as `Score += 1` puts the same line on both the read and the write edge. For per-entity
listeners, a `ref`/`in` parameter is the access, so its location is the parameter's declaration. Each location of
a spawn-initialization write carries `spawnInit: true` individually, so a listener that both initializes new
entities and writes existing ones shows which line is which. Built-ins written by `Spawn`/`Destroy` (`Entities`)
point at the call.

**D29. Frame traces.** The runtime keeps the last 600 frames. Per listener run: name, position in the analyzer's
execution order, duration, entities processed (per-entity listeners; counted by the generated dispatcher), and
the variables it changed with counts. A global counts as 1; a component counts changed entity values; an event
counts emits; `Entities` counts spawn and destroy requests. Per frame there is also the sink phase duration and
end-of-frame counts (spawned, destroyed, emits per event). Values are not stored.
Measured cost, from `TraceTests.TracingOverheadIsSmall` (2,000 Asteroids frames, three runs): 0.07–0.10 ms per
frame with or without tracing. The difference (−21% to +22% across runs) is within measurement noise, so tracing
is always on (`RippleRuntime.Tracing` can turn it off).

**D30. Pause and step live in the runtime, hosts call `Advance`.** `Advance(input, renderer)` runs one frame
unless the program is paused with no step pending. In that case it only re-runs the sinks so the window keeps
showing the last frame. Sinks write nothing, so redrawing changes no state. The input callback is invoked only
when a frame actually runs, which is how "input is not applied while paused" is enforced. A pending hot-reload
swap is applied at the start of the next real frame, so a reload made while paused takes effect on the next
step or on resume. `Step` while running is refused (`/api/control` answers 409).

**D31. Build order.** The N2 side-panel tabs were built together with the new renderer (N4) rather than first on
Cytoscape, which N4 replaces. The N2 analyzer work and the N3 runtime work came first, each ending with a
passing build and test run.

**D32. Graph controls.** The editor keeps the controls chosen earlier in this project: right-click a node to pin
or unpin it, left-click to open its code. Pinning any node (not only a variable) shows one level of connections
around it, which is what "click to expand one hop" provided before. Clicking an edge shows its source lines in
References. Left-clicking a variable while the References tab is open updates the references and loads the code
without switching tabs.

**D33. Layout stability is per view.** "Keep node positions stable across re-renders and reloads" applies within a
view: the whole graph, or a particular set of pins. Each view keeps its own positions, so re-renders, reloads,
live updates and reveal-after-save never move existing nodes, and new nodes are placed by dagre around them
(aligned to the existing ones, then nudged clear of overlaps). Changing the set of pins is a different view and
gets its own layout, so a focus view is laid out around its pins rather than inheriting scattered whole-graph
positions. Switching back restores the earlier positions. **Tidy** lays out the current view from scratch.

**D34. How the live visuals were verified.** The browser pane used for verification was hidden, and a hidden page
gets no `requestAnimationFrame` callbacks (measured: 0 per second). So the checks combine:
- instrumentation in the page over 20 s of live play: 12 asteroid hits gave 11 `ScoreOnHit` pulses (two hits 26
  frames apart merged under the 3 Hz cap); `Integrate` stayed at steady hot heat with 0 pulses; at most 2 pulses
  per second on any element (minimum gap 445 ms); 12 write markers queued into `Score`; read markers queued on all
  five `Velocity` read edges every message;
- screenshots, each of which renders one frame: write dots and read rings in flight right after a hit, the
  focus views, the frame view of a hit frame, and the tables;
- the replay sequence, run by stepping the animation loop with simulated time: focus visited the hit frame's
  listeners in trace order, with reads before writes.
The cost of the animation loop was measured directly: 0.28 ms of script per frame for the full Asteroids graph
(50 nodes, 129 edges) with a marker on every edge. Paint time is not included in that number. `?reduced-motion` in
the URL forces reduced-motion mode, so it can be checked without changing OS settings.

**D35. Frame strip scale.** Bars are proportional to frame duration with 16.7 ms at three quarters of the strip
height (a dashed line marks it). Bars are at least 2 px tall so they stay visible and clickable, and they are
colored within / near (over 75% of the budget) / over budget. Ripple frame times for the demo are around
0.05–0.15 ms, so most bars are short and green; that is accurate rather than a display problem.

**D36. Presenting a frame is not frame time.** In a window, `EndDrawing` presents the frame and waits for the next
60 fps tick. Frame traces exclude that wait, so the frame strip measures the program, not the display rate
(before this fix every windowed frame read about 16.6 ms, "near budget"). The CLI also honors a `PORT` environment
variable when `--port` is not given, so tools that assign ports can start a second editor next to a running one.

## Flow view (requested after N5, revised)

**D37. Show toggles instead of views.** Two toggles, Variables and Functions; at least one stays on. Functions only:
blocks joined by variable lines that leave the writer and split per reader; built-ins and unwritten state come from
a "frame start" block. Variables only: variable nodes joined by function lines, which meet at a small junction
named after the function. Both: the bipartite read/write graph. Each node appears once. The earlier forward-only
layout with dashed "previous frame" copies was removed at the user's request, so data may loop back. Dagre breaks
cycles greedily, and cross-frame edges get a lower weight so the frame order dominates the layout. The Graph view and
pins are gone; the choice of toggles is remembered.

**D38. Line shapes and cable routing.** A line is backward when it carries data across a frame boundary: a
`Previous` read, a spawn-init write, or a writer that runs at or after its reader in the frame order. A line whose
target column is at or left of its source column also counts as backward. Lines are routed like cabling, after
dagre places the blocks:
- Everything leaving one port in one direction is one cable. It runs as a single trunk and splits only where a
  branch drops to its block.
- A cable that passes columns runs along one lane at a single height. The lane must clear every block it passes and
  every other lane beside it. Lanes are placed longest cable first. Each takes the free height that crosses the
  fewest runs already placed, preferring the median of its ends.
- Vertical runs sit in the channels between columns, 4 px apart. Their left-to-right order in each channel
  minimizes crossings: crossings between two runs depend only on their relative order, so it is an insertion and
  swap search on pairwise costs. Channels widen to fit their runs.
- Lines that run right to left go through return trays above or below the blocks, on the side nearer their ends,
  with the shortest returns innermost so they nest.
Ports: every line enters and leaves its node at a port of its own, so a node's inputs and outputs run in parallel
and can be counted. In the functions view a port is a variable (one cable fans out from it to every reader); in the
other views a port is the node at the other end. Blocks grow 13 px per port (ellipses 16, for their curve), and a
function in the variables view is a narrow bar with ports 8 px apart. Lines meet each outline where it really is on
that side (curved for ellipses, slanted for events and sinks).
Forward cables are square; backward cables have rounded corners.

Measured on the demo's densest view (functions only, 1° around `Integrate`: 14 blocks, 137 lines, 35 cables):
- Each lane at the free height nearest its port: 1,019.
- Nearest the median of its ends: 810.
- Crossing-aware placement: 792.
Six distinct dagre configurations (acyclicer on or off, three edge weightings; this dagre build ignores the ranker
option) ranged from 777 to 845, so the remaining crossings come from the graph itself. The default configuration stays.

**D39. Glow instead of moving dots.** Pulses follow the frame rate. Each live message carries a per-frame timeline
of which listeners ran and which (listener, variable) writes changed something. The editor fires each pathway once
per frame it was active, spaced 1/60 s apart. A firing sets a flash (fades over a 180 ms time constant) and adds
heat (cools over 900 ms). Brightness is 0.6·(1 − e^(−0.4·heat)) + 0.3·flash. A single firing blinks, and a pathway
firing every frame settles into a steady bright glow.

Each cable has its own color: one per variable (per function in the variables view). Forward cables use 8 distinct
warm hues and backward cables 8 distinct cool hues, handed out column by column and top to bottom so neighbours
differ. Idle cables are drawn at 45% opacity. Brightness raises opacity and width, and only the top of the range
whitens the hue (at most 35%), so a glowing cable stays recognizable. With reduced motion there are no flashes, only
heat that cools 2.5× slower. Nothing is scheduled while the tab is hidden, because it gets no animation frames to
apply the firings.

**D40. Navigation.** One node (a function or a variable) is always selected and gets an inspect ring. If its kind is
hidden, the view centers on its nearest visible neighbor.

Zoom is by columns. Columns belong to the whole program: dagre ranks every node of the current mode once, cached per
graph version and mode, so a block keeps its column whatever is on screen. The view shows a window of 2n + 1 columns
around the selection (3, 5, 7, ...), with every block in those columns. Near either end of the program the window
shifts so it still has 2n + 1 columns; at the widest it shows the whole program, which may be an even number.
Zooming in past 3 columns switches to degrees of separation: 2°, then 1° (see D42). A step that would show exactly the same nodes is skipped. Wheel, `+`/`−` and the zoom
buttons step through these levels. There is no zoom-out limit: the camera frames the whole view however small that
makes it (the earlier 0.5 minimum scale was removed at the user's request; zoom-in is still capped at 1.4).

Connections that lead out of view are drawn as the top port on their side of a block: a short dashed stub with a
count ("+3"), above the block's real lines, so the counts read as part of the stack of inputs and outputs.

Within the window, heights start from the whole-program layout and settle over six sweeps. Each block moves halfway
toward the weighted mean height of its linked blocks (same-frame links weigh 4, cross-frame links 1). Each column is
then re-sorted and packed 18 px apart. Empty bands taller than 60 px are closed up, because a block with no links in
the window keeps its whole-program height. The cable router (D38) then spaces the columns.

Arrow keys move the selection: left to a feeder, right to a reader, up and down within a column. Clicking selects a
node and opens its code. The camera always frames the whole window, with no free panning. Clear zooms out to the whole program. Blocks that stay on screen glide between views (not with reduced motion). Static
files are served with `Cache-Control: no-cache` so a browser never runs a stale copy of the editor.

**D41. Pins.** A pinned node always stays on screen. Right-click a node to pin or unpin it (P does the same for the
inspected node); right-click no longer just selects. Pinned nodes get a pin badge and an accented outline.
They are listed as chips in the toolbar: click a chip to inspect that node, or × to unpin it. Pins are remembered per program and dropped when
a node leaves the program.
- **The view must contain the selection and every pin.** The column window slides off-center, just far enough to
  take in the pins at the current width. When a new selection is too far away even so, the view widens one level at
  a time until everything fits.
- **Zooming in is refused** when the narrower view would leave a pin out; a toast names the pin. Zooming out is
  always allowed.
- **Pins on hidden kinds:** a pinned variable has no node while variables are lines (and likewise for functions). It
  stays pinned, its chip is faded, and it does not constrain the view.
Pins were removed with the old Graph view (D40). This brings them back as a constraint on the view, not as a
separate layout.

**D42. Degrees follow control flow.** A degree view shows what is within N degrees of the selection along control
flow. Each step is one degree: a function to a variable it writes, or a variable to a function that reads it (reads
and `Previous` reads alike).
- **Downstream** blocks are reached only going forward: what the selection writes, who reads that, what they write.
- **Upstream** blocks are reached only going backward: what the selection reads, who writes that, what they read.
- **Directions never mix**, so siblings are never reached: other readers of what the selection reads, and other
  writers of what it writes.
Around `FireBullets` at 2°:
- `FireBullets` → `Radius` → `AsteroidBounce` (downstream) is shown.
- `ShipControl` → `Rotation` → `FireBullets` (upstream) is shown.
- `SplitAsteroids` → `Rotation` → `FireBullets` is shown as well: it really is upstream.
- `Restart` and `DestroyShip` are not: they only share variables with `FireBullets`.
The first version followed data forward only, which dropped every upstream block. The user corrected it to this rule.

A degree view is not limited to a window of columns: it spans exactly the columns its nodes occupy, so it can be
wider than the 3-column view it zooms in from. In the functions view, 1° is the selection alone: its neighbors are
variables, which are lines there, so they appear as "+n" stubs.

**D43. Columns are degrees.** Zoom is one number, N degrees, and the view has one column per degree: the selection in
the middle, upstream blocks N columns to its left by their degree, downstream blocks to its right. So 1° is 3 columns,
2° is 5, and so on. A side with nothing at some degree has no column there; around `FireBullets` in the functions
view, nothing is 3 steps upstream, so 3° shows 6 columns.

This replaces two earlier schemes: the window of whole-program dagre columns (D40) and the degree levels below
3 columns (D42). Dagre's whole-program layout now only seeds the blocks' starting heights.
- **Counting:** a degree is one hop between the nodes the current view draws. In the functions view a variable is a
  line, so `FireBullets` → `AsteroidBounce` (through `Radius`) is 1°. With variables shown it is 2°, as in D42.
  Otherwise the D42 rule stands: downstream only forward, upstream only backward, never mixed.
- **Reached both ways:** a block reached in both directions (through a loop) sits on the nearer side, downstream on a
  tie.
- **Zoom and Clear:** zoom steps N by one; zooming out stops once everything the selection reaches is in view. Clear
  goes straight there.
- **Pins are centers too:** what is within N degrees of each pin, upstream and downstream, is shown as well, by the
  same rule.
  - A pin the selection reaches sits at its degree from the selection, and its neighbours fan out from that column.
    Pinning `BulletHits` (1° upstream of `ScoreOnHit`) at 1° adds what feeds `BulletHits` in column −2 and
    `SplitAsteroids` in column 0.
  - A node reached from the selection keeps its place. Otherwise it goes with the pin fewest degrees away.
  - A pin the selection reaches must be within N, so zooming in that would drop it is refused.
  - A pin the selection cannot reach either way gets its own band of columns beyond the view on its side of the
    program (it sits 2N + 1 columns out).
  - Zooming out stops only when neither the selection nor any pin reaches anything further.

**D44. Only degree steps are drawn.** A line between two shown blocks is drawn only if it is a step of the degree
count. Downstream, that is a line from a block at degree d to one at d + 1; upstream, from d + 1 back to d. This holds
for the selection or for any pin, within N.
- **Hidden:** every other line between shown blocks, such as upstream straight to downstream, between blocks at the
  same degree, or a loop back toward the selection.
- **Loops:** a block reached both ways (`Integrate` both reads `FireBullets`'s `Velocity` and feeds its `Position`)
  sits on one side. Its step on the other side would run back across the selection, so it is hidden too.
- **Result:** every line of the selection's degree count runs exactly one column to the right.
- **Pins:** a pin's degree steps are all drawn, to the same degree as the selection's, wherever its neighbours sit.
  Its neighbours are placed by the selection's columns, so its lines may run within a column or back to the left
  through the return trays. Before this, the column rule hid most of them. With `ShipCrash` pinned beside
  `FireBullets` at 1°, 12 of its 16 lines were hidden; now none are.
- **"+n" stubs** still count only connections that lead out of view, not the hidden lines between shown blocks.

Measured around `FireBullets` in the functions view:
- At 1°, 31 lines are drawn and 115 hidden, 79 of them upstream-to-downstream.
- At 2°, 36 are drawn and 121 hidden.

**D45. Whole-graph zoom level.** One zoom step past the widest degree view shows the whole program: every node and
every connection. Blocks sit in their whole-program dagre columns, and every link is drawn, including those D44 hides
in degree views. Backward links return through the trays. The label reads "All".
- Zooming in from it returns to the widest degree view.
- Clear goes straight to it.
- Pins and the selection are still marked, but they do not constrain the view, since everything is in it.
In the demo's functions view this is 23 blocks and 167 lines; with variables shown, 42 nodes and 111 lines.

**D46. Insert panel.** "+ Insert" (or N) opens a panel for adding code. It replaces "+ New", which asked for a name and
guessed the kind from its capitalization (uppercase made a function, lowercase an `int`); that guess cannot make most
kinds, since the demo's variables are capitalized too. Each insert writes one new fragment (`Name.cs`), reloads, and
selects the new node with its code open. Types do not become graph nodes, so for those only the code opens.

The panel picks a kind and a name (and a type where one applies), and shows a live preview of the code. Templates:

| Kind | Template |
|---|---|
| Function | `void Name() { }` |
| Per-entity function | `void Name(in T A, ref T B) { }` |
| Drawing function | a `DrawText` call |
| Global variable | `T Name = default;` (`0`, `0f`, `false`, `""`, `Vector2.Zero`, ...) |
| Component | `Component<T> Name;` |
| Event | `Event<T> Name;` |
| Helper | `T Name(T value) => value;` |
| Type | `record Name(int Value);` |

- **Per-entity functions:** pick each component as `in` (read) or `ref` (write); a selected component starts as `in`.
- **Names:** must be C# identifiers not already used; the panel says why when one isn't.
- **Checked:** every template was inserted into a scratch copy of the demo and analyzed without diagnostics.
- **An empty Function is a sink:** it is classified as one (SPEC 5.5: a listener that writes nothing is a sink)
  until it writes a variable. Its hint says so.

The −/+ zoom buttons next to the degree label were removed. The wheel and the +/− keys still zoom.

**D47. A black hole in the demo.** The Asteroids demo has a black hole at the center of the screen, written as
ordinary Ripple fragments:
- **`BlackHoleMass`** (global, 600000): the pull, acceleration = mass / (distance² + 40²). That is about a fifth of the
  ship's thrust at 100 px, and more than its thrust inside about 25 px. 0 turns gravity off; it can be tuned live in
  the editor.
- **`EventHorizon`** (global, 22): the black hole's radius.
- **`BlackHolePull`** (helper): the softened inverse-square acceleration.
- **`Gravity`** (per-entity): adds the pull to every moving thing's `Velocity`. It reads last frame's position, through
  a `[Previous] in` parameter, because reading the current one would close a cycle through `Integrate`. That is the
  same pattern as `AsteroidBounce`.
- **`Swallow`**: asteroids and bullets that cross the horizon are destroyed, with no points and no pieces.
- **`DrawBlackHole`** (sink): a black disc inside shimmering accretion rings.

Changes to existing fragments:
- **`ShipCrash`** also hits a ship inside the horizon, even an invulnerable one. Ship hits keep a single writer: an
  earlier draft emitted them from `Swallow` too, which added an RP010 warning on `ShipHits` and allowed two hits per
  ship in one frame.
- **`SpawnShip`** puts the ship at (0.75 × width, 0.5 × height), right of the hole and facing up. The center is the
  hole now.

An idle ship drifts in after about seven seconds (it is 100 px closer after 4.7 s); that pressure is the point.

Tests:
- Tests about controls, shooting and crashing turn gravity off (`rt.WithoutGravity()`), as do the hot-reload thrust
  measurements, and they use the new spawn point.
- Five new tests cover the black hole: graph wiring and order, the pull, no pull at mass 0, asteroids vanishing
  without points or pieces, and a ship lost even while invulnerable.
- The demo still has exactly the five expected warnings.

**D48. Hidden functions are lines.** With functions hidden, each function is drawn as lines from every variable it
reads to every variable it writes. This is the mirror of the functions view, where a variable is a line from each
writer to each reader. It replaces the junction nodes of D37, which had become narrow bars once every node got
ports. One cable per function fans out from a variable's port, colored per function, and hovering it names the
function and what it reads and writes.
- A function that reads nothing draws from the frame start.
- A sink (writes nothing) draws no line, just as a variable nobody reads draws none in the functions view.
- Degrees in this view count variable-to-variable hops through a function.

## Code intelligence (CODE_EDITING_SPEC.md)

**D49. Architecture.** `src/Ripple.Language` references `Ripple.Core` and Roslyn's CSharp.Features and
CSharp.Workspaces at 5.9.0, the same version as Microsoft.CodeAnalysis.CSharp. It knows nothing about HTTP or the
runtime.
- **Program interfaces:** it sees the program through `IProgramContext` (the disk analysis, `ProgramHost.Version`) and
  live numbers through `ILiveInfo`. `Ripple.Editor` implements both over the running `ProgramHost`
  (`HostLanguageContext`, `RuntimeLiveInfo`: rates over the last 120 traced frames). The spec says "created from a
  ProgramHost"; an interface keeps the service runtime-free, so an LSP server can host it unchanged.
- **Workspace:** one `AdhocWorkspace` with the default MEF parts. Its solution holds the prelude plus one document per
  fragment, wrapped exactly as the analyzer wraps it. Solutions are derived from the workspace's empty one and never
  applied back.
- **Requests:** `Rebuild` (on every `Reloaded`) builds a new solution and swaps one reference. A request applies its
  buffer with `WithDocumentText` to whichever solution is current, so nothing is kept between requests.
- **Analysis cache:** full Ripple analyses of a buffer are cached by (program version, fragment, SHA-1 of the text),
  the last 16 only.
- **Warm-up:** runs in the background at startup (a completion, a hover, a signature help and a check); the page shows
  "Code tools starting…" until it is done.
- **Position mapping:** fragment offset o is document offset `WrapperPrefix.Length + o`, through `SourceText.Lines`, so
  CRLF fragments map correctly. Results outside the fragment are dropped.

**D50. Shared rule tables.**
- `ApiRules` (RP015) and `ConstructRules` (RP006 keywords) moved out of the analyzer into `Ripple.Core/Rules.cs`, and
  `TypeRules.IsImmutable` was added. The analyzer and completion now call the same code.
- `ApiRules.IsDisallowedTypeName` judges types known only by namespace and name (completion items from unimported
  namespaces).
- `ConstructRules.DisallowedKeywords` is the analyzer's RP006 modifiers plus await, lock, fixed, class, interface,
  namespace and event.

**D51. Completion.** Roslyn's `CompletionService`, filtered by the text before the cursor (prefix, camel humps,
substring), capped at 200. Ripple's rules from C4 apply.
- **Speed:** one `LookupSymbols` per request resolves every item by name; an earlier version did one per item.
- **Insertions:** `GetChangeAsync` is used only for snippets and items whose display text has a parenthesis, at most 20
  per request. Generic types insert their name, as Roslyn's own change does. Every other item inserts its display text
  (or Roslyn's `InsertionText`). Asking for every generic type's change was what made the first version miss its
  budget (435 ms p95).
- **Unimported namespaces:** types from namespaces the prelude does not import are offered fully qualified, because
  fragments cannot have `using` directives (RP006).
- **Per-entity parameters:** a listener's `ref`/`in` parameter named after a component counts as that component in
  completion, hovers, references and semantic colors. Inside `ShipControl`, `Velocity` shows
  "component Vector2 · 4 entities".
- **Declaration templates:** in an empty fragment, completion offers the Insert panel's templates (D46) as snippets.
  The table now takes placeholders (plain for the panel, tab stops for completion), so one table serves both.

**D52. Signature help, hover and built-in docs.**
- **Signature help** uses the semantic model, since Roslyn's service is internal: the innermost argument list, the
  member group or constructors, and the active parameter by separator count or by name.
- **Built-in docs:** `Ripple.Builtins` generates its XML documentation file. Roslyn's `XmlDocumentationProvider` lives
  in the Workspaces package, which the analyzer does not reference, so `Ripple.Core` has a small
  `DocumentationProvider` (`XmlDocs`) for it. The built-ins (variables, Spawn, Destroy, random, drawing, Previous,
  Emit) gained `///` comments, since few had any.
- **Hover** is Roslyn's QuickInfo plus the Ripple section of C5. Writers and readers are `ripple:/Name.cs` links,
  opened through Monaco's link opener (they select the node, or open the fragment).

**D53. Live diagnostics and the graph preview.**
- **Diagnostic spans:** `RippleDiagnostic` has `EndLine`/`EndColumn` from the Roslyn span. A diagnostic with no span
  (a cycle, a whole-fragment rule) gets a first-line marker instead of a zero-width one, which Monaco would not attach
  quick fixes to.
- **Cycles:** `ProgramGraph.Cycles` records each cycle as a path alternating listener and variable, from the same
  search that writes the RP014 message. `newCycles` compares them.
- **Graph delta:** compares read, write and previous-read edges (not helper calls). `kindChange` uses friendly names
  ("listener", "per-entity listener", "sink"). `orderChanges` counts listeners whose position in the order changed.
- **Display:** the strip shows the delta, and other fragments' new diagnostics are listed as "(unsaved, elsewhere)"
  links.
- **Ghost edges:** in the lines-only views a proposed edge to a hidden variable or function is drawn through it, to
  its readers or writers on screen.

**D54. Rename keeps running state.**
- **The rename:** Roslyn's `Renamer` on a solution that includes the buffer. A component's per-entity parameters are
  separate symbols, not references to the component, so they are renamed with it, one at a time. Renaming such a
  parameter alone is refused (it must name a component, RP012).
- **Validation:** the new name must be an identifier and not a keyword. It must not be reserved (RP017), or collide
  case-insensitively with a declaration or fragment (RP021). The renamed program must not have more errors than before.
- **Apply:** the editor server writes each file to a temporary dotfile, which the watcher ignores, and moves it into
  place. This happens inside the new `ProgramHost.Reload(writeFiles, renames)`, under the reload lock, so the watcher
  cannot reload a half-renamed program. Exactly one reload follows.
- **State:** `StateStore.Rename` moves values, tables, event queues and Previous snapshots to the new names at the
  swap; if binding fails they move back. `ProgramHost.Reload(renames)` exists as the spec names it.

**D55. Quick fixes and formatting.** One class per fix in `Ripple.Language/Fixes`.
- **Fixes:** cycle → `Previous` (preferred); mutable type → immutable; file name mismatch (rename the declaration, or
  the file); move an extra declaration out; reserved name → rename; unknown name → the closest program or built-in name
  within edit distance 2.
- **Extract helper:** a refactoring that is offered only when the extracted program analyzes without new diagnostics.
  A selected `Position[e]` or `Previous(X)` is passed as one value. A whole table or event in the selection prevents
  the action, since helpers cannot take them.
- **Cycle fix:** uses the variable and listener the RP014 message suggests, and that listener's read sites. When the
  fix is in another fragment, the open buffer is written with it, as a rename does.
- **Formatting:** Roslyn formats the fragment span inside the wrapper, which indents the declaration as a class
  member. That one level is taken off again, never inside a multi-line string. The fragment keeps its own line endings
  (Roslyn writes `Environment.NewLine`). Formatting every demo fragment leaves the graph identical (a test).
- **Format on save:** a checkbox, off by default and remembered in localStorage.

**D56. API shape.**
- **Responses:** every route returns an object, so it can echo `version` and `programVersion`. Definitions are
  `{ locations }` and code actions `{ actions }`, not the bare arrays in the spec's table.
- **Status:** an extra `POST /api/lang/status` returns `{ ready }` for the warm-up message.
- **Errors:** a cancelled request answers 499; a failure inside the service answers 500 `{ error }` and never touches
  the program.
- **Applying edits:** rename and code-action apply return the reload's result and the open fragment's text on disk
  (it may have moved), which the client shows.
- **Client:** `wwwroot/lang.js` holds the Monaco providers and loads before `app.js`. Shift+F12 on a program variable
  opens the References tab; on anything else, the peek view. Show in Graph on a helper (helpers are not drawn) selects
  a function that calls it.

**D57. Measured.** On the warm demo, three runs of the budget test:
- completion p95 101–119 ms (budget 150);
- hover and signature help 12–15 ms (budget 100);
- check 212–239 ms (budget 300).

The CLI's build output grew from 30.7 MB to 49.4 MB (18.6 MB added):
- Features 5.4 MB, Workspaces 4.1 MB, CSharp.Features 2.3 MB, CSharp.Workspaces 0.9 MB;
- localized resource files 4.2 MB;
- Humanizer, System.Composition, Elfie, Scripting and others 1.4 MB;
- Ripple.Language 0.2 MB.

Verified in a browser:
- Completion in `ShipControl` shows `Velocity` with its live entity count.
- Typing a write to `Lives` shows RP010 and the strip after 440 ms (400 of them the typing pause), without a reload.
- In a scratch copy of the demo driven by a shooting input script:
  - renaming `Score` to `Tally` with F2 kept the score (140), moved the file and updated every use;
  - the RP014 quick fix added `[Previous]` to `Integrate`'s `Velocity` and the program reloaded cleanly;
  - extract helper made `Step(Vector2 velocity, float deltaTime)`.

## History, replay and the why chain (HISTORY_SPEC.md)

**D58. Chaos.**
- **Keys and the hash:** `ChaosKey` and `ChaosHash` live in `Ripple.Builtins/Chaos.cs`. `int` and `long` share one
  type tag, so an integer is the same key whatever its width; every other type has its own tag. Enums convert through
  `System.Enum` (a boxing conversion, which C# allows before a user-defined one) and key on their underlying number.
  Strings use FNV-1a over UTF-16 code units. A test fixes the outputs for every key type, including `-0.0f` and NaN.
- **Reserved names:** `Chaos`, `ChaosRange`, `ChaosDirection`, `ChaosKey` and `RunSeed`.
- **The removed built-ins:** `RandomFloat` and `RandomRange` stay on `ProgramBase` as `[Obsolete]` methods that throw.
  Completion hides them, and the analyzer reports only errors, so the obsolete warning never shows.
- **StartWave's keys:** the spec lists five (`RunSeed`, `RoundStart`, `Wave`, the asteroid index and a salt), but
  `Chaos` takes four. `StartWave` makes a round key `Chaos(RunSeed, RoundStart, Wave)` and passes it as a float key
  alongside the index and the salt.
- **RoundStart:** starts at 0, which is the first frame, so no listener has to set it then.
- **The Use Chaos fix:** proposes at most three context keys (loop variables, event payload fields, then integer or
  enum globals the listener reads) plus a salt. The salt is 1 + the number of chaos and random calls before this one
  in the declaration.

**D59. RP015 and RP024.**
- **RP015:** `GetHashCode()` is banned on any receiver, along with `System.HashCode` and `System.Guid.NewGuid`
  (`ApiRules.BannedMethods`). `Stopwatch` (System.Diagnostics) and `Environment.TickCount` stay covered, and tests
  check both.
- **RP024, beyond the spec:** strings are not the only per-process hashes. Tuples and `System.Numerics` vectors hash
  through `System.HashCode`, which is seeded per process, and reference types without value equality (such as
  immutable lists) hash by identity. RP024 reports these too. Records and structs are judged by their fields, and
  primitives, enums, `Entity` and `Color` are stable.
- **What counts as iteration:** a `foreach`, or an order-sensitive LINQ call on the collection (`Count`, `Any`,
  `Contains`, `Min`/`Max` and the `To…` conversions are exempt).
- **The Sorted fix:** offered only when the key is comparable without a custom comparer. It renames the collection
  type where the iterated value is declared: in the open fragment for a local, or in the global's own fragment
  (written to disk with the open buffer, then one reload).

**D60. RunSeed.**
- **The CLI:** windowed runs print `Run seed: N (--run-seed N repeats this run)`. `--seed` now fails with exit code
  2 and a message that points to `--run-seed`.
- **The tape:** `StateJson.Dump` includes `runSeed`. The seed is a runtime option, so it survives hot reloads and is
  part of every snapshot's context.

**D61. The history model.**
- **Records:** record f holds the snapshot at the start of frame f, before its host edits, plus the edits, the input,
  the trace, the end-of-frame hash and the code version.
- **The cursor:** the frame whose end state is on screen; the head is the newest computed frame. The state at the end
  of frame f is record f+1's snapshot, or a separately kept head state for the head. The cursor can move within
  [oldest, head].
- **Host edits:** `SetGlobal`, `SetComponent`, `SpawnNow`, `DestroyNow` and screen size are recorded. Behind the head,
  an edit changes the past, so the frames after it become stale.
- **Which program a snapshot belongs to:** `CompiledProgram.Id`, which is unique in the process. Restoring under the
  same program puts the values back in place, with no re-bind, and keeps `_runAllGlobals` as recorded. Under another
  program the store is rebuilt with the snapshot's own types and the current program re-binds exactly as a hot reload
  does, which also sets `_runAllGlobals` and resets Previous snapshots of globals.
- **`StateStore.Rename`:** not replayed. A snapshot taken before a rename restores the old names, and the re-bind
  reinitializes them (RP018).

**D62. ComponentTable on an immutable map.** `_live` is an `ImmutableSortedDictionary`, so snapshots, Previous copies
and enumeration while writing are reference copies. `Component<T>` enumeration no longer copies the table.

| Demo, per frame, mean | Without tracing | With tracing |
|---|---|---|
| `SortedDictionary` (before) | 0.061 ms | 0.074–0.090 ms |
| Immutable map, recording off | 0.061 ms (p95 0.080) | — |

**D63. Hashes and the recording budget.**
- **Hashing:** each variable is serialized through `StateJson` into a 64-bit XxHash (System.IO.Hashing 10.0.0).
  Variables in the frame's changed set are hashed again and the rest keep their previous hash. Events are hashed from
  the payloads emitted that frame. Built-ins are left out except `Entities` (live set and next id): Keys come from the
  tape and Time from the frame number.
- **Measured** (demo, 2000 frames with input):
  - recording adds 0.063 ms per frame on average and 0.056 ms at p95 (the budget is 0.3 ms);
  - a full history of 600 frames keeps about 8.5 MB of heap alive (the budget is 64 MB).

**D64. Stale frames and the determinism check.**
- **What counts as stale:** a record is replayed as stale when it is marked stale (by an edit or reload behind the
  head) or was computed by another code version. A reload at the head followed by a seek back and forward therefore
  recomputes the frames too, as the spec's "seeking forward past frames computed with older code" asks.
- **The determinism check:** applies only to records computed by the current code. A mismatch adds RP102 naming the
  differing variables and pauses.
- **The divergence point:** reset by every change; recorded at the first recomputed frame whose hashes differ from
  the old timeline's for variables present in both.

**D65. Time scale.** The accumulator counts host ticks rather than wall-clock time: at ½×, ¼× and ⅒× a frame runs every
2, 4 or 10 ticks. Both hosts already tick once per frame interval, and counting ticks keeps 1× at exactly one frame
per tick, with no catch-up bursts. Keys pressed on ticks that run no frame count as pressed on the next frame that
runs. The headless loop passes `scaled: false`.

**D66. Stepping behind the head is immediate.** Windows throttles a hidden game window to about 2 ticks a second, so a
step that waited for the window's next tick took seconds whenever the editor covered the game. Behind the head,
`Step()` now recomputes the frame from the tape at once, and the window draws it on its next tick. At the head a
step still waits for a host tick, because it needs live input.

**D67. Take-over and loops.**
- **Take-over:** a click in the window (without scripted input) calls `TakeOver`.
  - Playback, or paused behind the head: cut the tape at the cursor and go live.
  - Paused at the head: go live.
  - In a loop: re-record from the cursor to the loop's end.
- **A live frame behind the head:** running one with `RunFrame` (tests) also cuts the tape.
- **A loop is a setting:** seeking or pausing keeps it, and Play resumes it. Ending it (Loop again, Esc, or Live)
  clears it.
- **Pinning:** the loop keeps references to its records. Looping never appends frames, so the ring never actually
  drops them.

**D68. Sandbox replays.**
- **The sandbox:** shares the live runtime's compiled program without owning it, records nothing, and keeps tracing
  on so the frame's event payloads are collected (cheap).
- **Per-entity listeners:** the entities they process come from the same query the dispatcher runs, taken just
  before the run.
- **Deep mode, where a write happened:** found from the stack trace, since the program's PDB maps lines to fragments
  through `#line 1`. A per-entity listener writes back through the generated dispatcher, and the analyzer's site for
  a `ref` parameter is its declaration, so these writes use the body lines that assign the parameter
  (`SourceSites.ParameterWrites`).
- **Measured** on the hit frame: 0.3 ms, deep 3.3–3.7 ms (the budget is 20 ms).

**D69. Why chains.**
- **When a value changed:** decided by comparing snapshots: the end of frame w against the start of frame w, for one
  entity's value when an entity is given. This is exact where the spec's coarse search through traces' `Changed`
  would not be, and it is cheap. The deep sandbox replay of that frame then says who changed it, from what, on which
  line, and what it read.
- **Questions:** carry an optional `beforeOrder`: "the value the listener at that position saw". A read changed
  earlier in the same frame points into that frame with the reader's order; otherwise it points to the frames before.
- **Keys:** steps end at "input" on the frame where `Keys` last changed. That includes a key going from pressed to
  held: Left pressed in frame 3 and still held answers frame 4.
- **Clock reads:** `Time`, `DeltaTime`, `FrameCount`, `RunSeed` and screen size come with no why link.
- **An event nobody emitted:** answers kind "initial" with an empty list.
- **Caching:** the last 12 deep replays are kept, keyed by frame, code version and hash.

**D70. Editor.**
- **Where it lives:** `wwwroot/history.js`, loaded before `app.js`.
- **The strip:** one right-aligned slot per frame, so frames keep their place as frames are recomputed.
  - The playhead can be grabbed within 6 px and dragged to scrub.
  - A click seeks there, and the frame view follows the cursor.
  - Dragging elsewhere selects a range for L.
  - Stale frames are ghosts on a faint band, diverged frames have an orange underline, and the divergence point is
    an orange triangle.
  - Reloads are ticks labeled `vN`, and the cut is a dashed line.
- **Where to ask why:**
  - W, or the "Why is X this value?" button, for the inspected variable;
  - a why column in the Variables tab;
  - a button in the References tab;
  - a link in variable hovers;
  - write labels and links during a replay;
  - chips for the frame detail's changed variables.
- **No graph context menu:** right-click stays "pin", as requested earlier, so the spec's context-menu entry point
  is the W key and the button instead.
- **The window overlay:** ASCII only, because Raylib's default font has no `·`, `×` or `½` glyphs. It is drawn one
  line below the top-right corner, so it does not cover the demo's wave counter.

**D71. API.**
- **Control replies:** keep `paused` and `frame` for older clients, and add the actions `oldest` and `takeOver`.
- **`GET /api/frames/{n}`:** now includes `payloads`.
- **Replay and why values:** shown in a capped form (16 entries for tables and event lists, with counts).

**D72. Verified.** In a browser, against a scratch copy of the demo running windowed with a scripted input. The game
window was captured with a screen grab, and it was made topmost so Windows would not throttle it.
- **Scrubbing:** dragging the playhead back 181 frames (3 s) showed frame 1566, and the window drew it with
  `PAUSED - Frame 1566`.
- **Stepping:** back and forward with the transport buttons.
- **Slow playback:** at ¼× it ran 16 frames a second, with the window showing `PLAYBACK 1/4x`.
- **Changing thrust behind the head:** at frame 1200, the recomputed playback diverged at frame 1260 in Position and
  Velocity; the triangle, `v1` tick and orange underline showed it.
- **Changing the split speed while looping 1640–1720:** the next passes split the looped hit's pieces faster (from
  about 120 to 310 px/s), while a piece from an earlier hit kept its velocity (keyed chaos).
- **Why is Score 290:**
  - ScoreOnHit at frame 1663, `Score += Points(hit.Size);`;
  - then BulletHits' `AsteroidHits.Emit(…)`;
  - then bullet #71's position;
  - then Integrate's `Position += Velocity * DeltaTime;`.
- **Replaying the hit frame with values:** "#12 ScoreOnHit · reads AsteroidHits = [1 item] · Score = 190 · wrote
  Score 190 → 290", with value labels on the edges.

The browser pane got no animation frames while it was hidden, so the replay animation was stepped by calling the
same `stepReplay` from a timer. For the same reason Monaco had not yet painted the before → after hint after the
written line (the line highlight showed).

**D73. Loop and transport, revised (requested after H6).**
- **Loop:** Loop (L, or `{ "action": "loop" }` with no range) plays the whole saved timeline, from the oldest frame to
  the head. Dragging across the strip no longer selects a range: a drag anywhere on the strip scrubs. The API still
  takes `{ from, to }`.
- **Where the controls are:** the transport (oldest, step back, play/pause, step, live, speed, loop), the mode badge and
  the frame number moved from the header to a bar on the timeline, above the strip.

**D74. Window buttons, inserting, and no replay overlay (requested after D73).**
- **Mouse buttons 4 and 5** in the editor move through the view history, like a browser: button 4 goes back to the
  node inspected before, button 5 goes forward again. Inspecting something new after going back drops the steps ahead.
  The game window does not use them.- **Inserting code:** the N key is gone. A quick right-click on empty graph space opens the insert panel for a function;
  holding the right button opens a menu of what to insert (functions and variables first). Right-click on a node
  still pins it, and the "+ Insert" button stays.
- **No replay overlay:** the frame banner, the animated replay (its controls, value labels and card) and the Why tab's
  Replay chain are removed. The graph always shows the program as it is now, paused, playing back slowly or live,
  and the only controls are the timeline bar's. The frame detail below the strip follows the cursor.
  `POST /api/frames/{n}/replay` and the sandbox remain, and the why chain uses them.

**D75. Cable colors and shapes (requested after D74).** The warm-forward / cool-backward split and the square-versus-round
distinction are gone. Every line has rounded corners, and cables take their colors from 16 hues evenly spaced around
the color wheel (`--hue-0..15`). They are handed out in a stride of 5, so neighboring cables differ. Lines that bring
last frame's data back are still routed around the columns, and `Previous` reads stay dashed. The legend no longer
describes the old split.

## Functions and variables (TRIGGERS_SPEC.md)

**D76. The instant engine.** Every global is a `GlobalVar<T>` cell and every component a `ComponentTable`, both living in
the host. A cell holds the committed value (what every read sees: the start snapshot) and the running invocation's own
latest write; the runtime is the `IWriteSink` every cell reports writes to. Each write is a happening (writer, variable,
entity, the old value in the writer's view, the new value). When an invocation ends its writes become one contribution
per variable: a set (its final value) or an add (an `apply` delegate that adds the same amount to any value, composed if
it added several times), and its own values are forgotten. Own writes are per invocation, so an on-set function that
runs twice in an instant does not see its first run's writes in the second; two `+= 100` runs settle to 200 because
each contributes an add. Settling is `(last set ?? start) + every add`, computed lazily, so an on-change function
later in the schedule sees its triggers' settled values. Commit writes globals' committed values and changed table
entries. Spawned entities' values stay in the table's pending area (no happenings) until the end of the instant.

**D77. Classifying writes.** A function adds to a variable when every write site is `+=`, `-=`, `++` or `--` on the
variable itself (not a member); anything else sets. Writes that only initialize a just-spawned entity do not count
either way (`FireBullets` sets a bullet's `Velocity` and adds recoil to the ship's: it adds). An add is not a read: its
effect is the amount. In a function that sets the variable, `X += a` is `X = X + a`, so it reads `X`. A `ref`
per-entity parameter adds only when every assignment adds and its type can subtract, since the runtime adds the
difference the function made (`ref string` with `+=` sets). Strings have `+`, so a global string `+=` adds
(concatenation in schedule order).

**D78. The world's inputs.** `Time`, `DeltaTime`, `FrameCount` and the key variables are written every instant;
`Started`, `ScreenWidth`, `ScreenHeight` and `RunSeed` in the first instant, and the screen size again when the host
resizes it. To keep traces small, only inputs some function triggers on are recorded as happenings; the others are
still values every read sees. Inputs are not forced to "changed" in the first instant (a key that is up stays
unchanged); `Started` and `Time` change naturally. Inputs that changed are listed with the instant's changed variables,
so on-change edges from keys pulse in the editor.

**D79. Deferred triggers.** A deferred edge carries what functions wrote: on set, each function-written happening; on
change, the change from start to settled value. Both are delivered at the start of the next instant to that function
only. What happens at the start of an instant (the world's writes, spawned entities, host edits, new globals) reaches
every listener directly, deferred or not, since it precedes every function. A deferred on-change parameter holds the
committed value (the previous instant's settled value).

**D80. Component triggers and entities.** A component trigger runs for an entity that is live, whether or not the entry
existed before: `Hit[rock] = …` on an asteroid that is being destroyed in the same instant still triggers
`ScoreOnHit` and `SplitAsteroids` for it. Writing a component to a live entity that did not have it now commits (it
used to be dropped). Deferred deliveries for entities destroyed meanwhile are skipped.

**D81. Entity ids and the tiebreak.** `Spawn` hands out ids in call order, and call order follows the schedule, so a
different tiebreak can give an entity a different id. Nothing else depends on the tiebreak: the test runs the demo
with reversed tiebreaks and compares every global and each component's values with ids left out. Making ids
independent of order would mean renumbering spawns at the end of the instant, which breaks ids a program stored.

**D82. Coming into existence.** Before the first instant every global's initializer is delivered as a write
(`$init`) and a change. A reload (or a hot reload into the past) queues the same for globals the bind created or
reinitialized; existing variables do not refire. Spawned entities' initial values are delivered as `$spawn` writes and
changes; host edits (`SetGlobal`, `SetComponent`, `SpawnNow`, the screen size) as `$host`. All of these wait in
`_pending`, which is part of the state: snapshots keep it, so replays and seeks deliver it again.

**D83. Traces and Why.** A trace keeps every happening, invocation (with what triggered it and its trigger depth),
settled value with its contributions, conflicts, and the deliveries of the instant. `ListenerRun.Changed` now counts
writes, not changes. The sandbox and deep replays (D68, D69) and `POST /api/frames/{n}/replay` are removed: Why reads
the traces directly. A step names the instant a value last changed, its start value, each contribution with the
happening or change that invoked its function (expandable: why did that happen?) and its source lines, and what those
functions read at the start of the instant. `GET /api/frames/{n}/trace` gives an instant's detail grouped by depth.

**D84. Demo migration.**
- Every function has a trigger; per-frame logic, collisions and drawing run on `Written<float> DeltaTime`.
  `FireBullets` runs when `KeySpace` changes, `Restart` when `KeyEnter` changes, `UpdateGameOver` when `Lives` changes.
- `Integrate` and `WrapScreen` are one function. `AsteroidHits` became the `Hit` component (written by `BulletHits`,
  listened to by `ScoreOnHit` and `SplitAsteroids` with `Written<AsteroidHit>` and `Entity`), and `ShipHits` the
  `Crash` component on the ship (`DestroyShip`, `LoseLife`). A global would have fired its listeners with the
  initializer in the first instant.
- `Score += …`, `Lives -= 1`, `Wave += 1` and the recoil add. Every `Previous` and the ordering comments are gone.
- The HUD is built into a `Hud` draw list only when `Score`, `Lives`, `Wave` or the screen width changes; `DrawHud`
  adds it to `Screen` every frame (a frame after the change, since it reads `Hud` at the start of the instant).
- **Timing changes, all a frame or less:** `Integrate` reads `Velocity` at the start of the instant, so thrust,
  gravity, recoil and bounces move the ship a frame later (explicit instead of semi-implicit Euler). After Enter, the
  new wave starts the next frame (`StartWave` reads `Wave` at the start of the instant). A key pressed and released
  within one window tick never changes `KeySpace`, so it fires nothing (it used to count as pressed).
- **Restart gives 3 lives, not 4.** The two values were written separately in `Lives` and `Restart`; the spec asks
  for one source, so both use the new constant `StartingLives` (3). Change the constant if 4 was intended.
- The user's own changes are kept: drag stays commented out, and `BlackHoleEnabled` (from wave 2) still gates the
  black hole. Tests about the black hole enable it.

**D85. Trigger parameters shadow their variables.** Inside a function, a trigger parameter's name is the parameter, so
the function reads the settled value through it and cannot write the variable through that name. A function therefore
cannot be its own trigger's writer; feedback loops need two functions. Renaming a variable renames every parameter
named after it (triggers and per-entity parameters); renaming a trigger parameter renames its variable; a trigger on a
world input cannot be renamed.

**D86. Editor graph (7.1–7.3).**
- The client maps graph nodes onto display kinds (variable, component, world variable; function, per-entity
  function), so the layout code keeps working.
- On-change edges are heavy and solid, on-set edges heavy and beaded, reads thin, deferred triggers dashed. Write lines
  carry `=` or `+` next to the writer's end, in a layer above the nodes so an inspect ring never covers them.
- Control flow (the degree view) follows triggers and writes only. Reads are drawn between nodes already on screen
  and never pulled in. On a variable's right side, what it triggers is above what only reads it.
- **Grouping:** "Group frame · draws" (on by default) leaves `DeltaTime`, `Time` and `Screen` out of the view; the
  functions they connect carry "⟳ every frame" or "▣ draws" badges. Inspecting one of them shows it anyway.
- Live pulses: an on-set edge fires once per happening of its variable in that frame (at most 8, spread over the
  frame), an on-change edge once per change. Reads no longer pulse. Live messages carry happenings per variable.
- The frame detail groups invocations by trigger depth ("inputs →", "their writes →", …), then settle and commit
  (with conflicts), output and the end of the instant.
- References tag each line as on-set trigger, on-change trigger, read, set, add or spawn-init. The insert panel asks
  when a new function runs (every frame, or on a variable's change or every write); Event and Sink are gone from it.

**D87. Language service (7.4).** Hovers on a trigger parameter say "runs on every write to X" or "runs when X changes"
with the live rate (writes or changes per second); hovers on variables list writers with their marks, on-set and
on-change listeners and readers. Semantic tokens mark trigger parameters with a `trigger` modifier (it replaces
`previous`). Completion classifies a method as a function when its by-value parameters are `Written<T>`, `Changed<T>`
or PascalCase (variables are PascalCase; helper parameters camelCase), and ranks the 49 key inputs after keywords
unless "Key" is typed, so they do not push everything else past the 200-item cap. Quick fixes: remove a redundant
`Previous` or `[Previous]` (RP031); add a trigger to a function with none (RP025: every frame preferred, or on a
variable it reads); turn a body read into a trigger parameter (only forms the function can take); turn a removed
`Event<T>` into a variable (RP032: `Emit` becomes a write, `foreach` becomes a `Written<T>` trigger). A converted event
gets the initializer's first-instant write like any variable, so a listener of a reference-type event sees `null`
once; the analyzer does not catch this.

## Variables, definitions, reactions (REACTIONS_SPEC.md)

**D88. Internal names.** Many fragments declare `void On(...)`, and a definition's name is also the variable code reads,
so the analyzer cannot compile fragments as written. Before compiling, the `Mangler` gives every reaction and every
definition (or definition part) an internal name of the same length: the last character becomes a CJK ideograph numbered
by the fragment (`On` → `O一`, `GameOver` → `GameOve丐`). Same length means every position in every diagnostic, site and
edit is unchanged. A generated `<definitions>` tree declares each defined variable as a field (`bool GameOver;`, or
`Component<float> Radius;` for a per-entity one), so code that reads it binds to the variable, not to one part. Every
message, hover, completion, rename and formatted text is unmangled before anyone sees it; completion never offers an
internal name. The language service's workspace holds the same mangled documents and the same declarations.

**D89. Keys, ids and file names.** A reaction's key is its trigger variable, mode (change or write), `Next`, sorted
iteration set and `Entity` parameter. Its id is `on [Next ][Written ]X[ per A B][ with Entity]`, which is also its
fragment name, and its label reads as English ("each frame, per Position, Velocity", "when KeyEnter changes", "next
frame, when FieldClear changes"). `T X` and `Changed<T> X` are the same key. Additive parts are named
`Screen per A B`. A reaction with no trigger has no key yet, so its file may have any name until it gets one.

**D90. Files follow keys.** When a save or a new fragment changes a reaction's (or part's) key, the server moves the file
to the new name before reloading and returns `renamedTo`; the editor follows it. Renaming a variable renames every
reaction and part file whose name mentions it (from the analysis of the renamed program), and renaming a defined
variable renames its definition parts. Quick fixes that change a key (add a trigger, read → trigger, the event fix, the
loop fix) write the fragment under its new name. Fragment names in routes and links may contain single spaces;
`ripple:/` links escape them.

**D91. `Next` waits a whole instant for everything.** A `Next` trigger delivers in the following instant whatever
happened in this one, including the world's writes, spawns and initializers. Visible timing change in the demo: the
first wave starts in the second frame (the field is clear in frame 0, `on Next FieldClear` runs in frame 1), and after a
restart the new wave arrives one frame after Enter. The demo's only `Next` is on `FieldClear`, with a comment: starting a
wave writes `Wave`, which `FieldClear` reads, so without the frame's wait it would be a loop.

**D92. Definitions never go stale.** Definitions are recomputed in schedule order when something they read was written,
changed or delivered, reading settled values. Two more places: (1) after spawns and destroys at the end of an instant,
every definition reading a table whose membership changed is recomputed from the committed state, so a count like
`AsteroidSize.Count == 0` is right at the end of the frame that spawned the asteroids (the change is delivered next
instant); (2) after a host edit (debugger or test), definitions are recomputed at once, and several edits between two
instants deliver one change from the first old value to the last new one, or none if they cancel out.

**D93. Parameters shadow variables.** A trigger or iteration parameter's name is the parameter: write the trigger
variable itself as `this.X`, and a reaction taking `in Vector2 Position` cannot index `Position[other]` (the demo's
black-hole code reads the `BlackHoles` definition instead).

**D94. Groups and conflicts.** A tag component (a `bool` component, or an enum component only written at spawn) derives
a group: the reactions iterating over it, triggered by it or spawning with it, the definitions taking it, and
transitively whatever reads those definitions (gravity reads `BlackHoles`, so it is in the `BlackHole` group). Several
setters of a variable that something reads is a warning (RP029), not an error.

**D95. Editor graph.** Variables and reactions are both shown by default. Every variable is an oval and every reaction a
rounded rectangle; per-entity ones (and a folded group) are stacks of three. With reactions only, a defined variable
stays a node (it is computed), fed by its defines edges. Heavy lines are triggers, defines and writes; thin are reads;
dashed are `Next`. Spawn-initialization writes are hidden. The legend is one line of the seven entries behind "?"; the
dotted outline that marked world variables is gone (they are placed instead: in the whole-graph layout every input is in
the leftmost column and `Screen` in the rightmost; degree views stay centered on the selection). Each derived group has a
chip in the toolbar that folds it into one stacked node and expands it again (double-clicking the node expands it too).
Right-clicking a node opens a menu: pin, react to its changes or every write (opening the existing block for that key,
or creating it), open or write its definition. Reactions show their labels in the graph, tooltips, references, timeline,
hovers and Why.

**D96. Quick fixes.** Merge (RP036) concatenates the bodies in fragment-name order under one parameter list (`ref` wins
over `in`); an early `return` in a body that is not last becomes `goto afterN;` to a label after that body, so it ends
only that body. The loop fix (RP030) is offered once per reaction link of the loop, from any reaction in it, and wraps
that trigger in `Next<…>` (member accesses on it move under `.Value`). "Turn into a definition" is offered when a
reaction's body is one assignment `X = expr;` of a global only it writes. "Combine triggers" (RP026) declares a tuple
definition `(int A, bool B) AAndB => (A, B);`; the reaction triggers on it and unpacks the values under their old
names. Read → trigger adds a trigger, or replaces a plain one (a `Written`/`Changed`/`Next` trigger is left alone).

**D97. Why.** A defined value is explained by its definition, in the frame it changed: "GameOver is true because Lives is
0 (frame 812)", with each input as a question in the same frame (definitions read settled values). When a definition has
not changed within the history it is still explained by its definition, as of the asked frame. A `Next` reaction's
contribution says "because Blink changed last frame, frame 811 (Next)", and the timeline lists `Next` deliveries first.

**D98. Demo tests.** Updated where timing or shape changed: tests start after two frames (D91); a crash test ends the
shield by setting `ShieldUntil` (the `Ship` component is a tag now); black-hole tests add a hole with `SpawnNow`
(nothing is enabled by a flag); the record-migration test declares its own record component, since the ship no longer
holds one.

**D99. Browser check of the `Next` pulse.** The browser pane was hidden during verification, so animation frames did not
run; the pulse was driven through the same live-message handler and its animation step called with explicit times
(0 → 50 %, waiting at 50 % until the delivering frame, then 50 → 100 %).

**D100. Degrees follow reads.** The degree view (zoom) counted only triggers, writes and defines as steps. Under the
reactions model nearly every reaction runs each frame on `DeltaTime` (a grouped hub, so not drawn) and gets its data
through reads, so a view reached a few nodes and then nothing more: the movement reaction showed 3 nodes at 1°, 4 at 2°,
and the next step jumped straight to the whole program. Every line now counts as a step, reads included, so zooming
grows a column at a time (the movement reaction: 7, 13, 24, 28, … of 48 nodes). Reads are still drawn thin, so what
causes a run stays distinguishable from what only uses a value.

**D101. Reactions are named by what they do.** Revises D89 and D90 (requested after M5). A reaction is declared with a
name that says what it does (`void FireBullets(bool CanFire)`), and that name is what the graph, hovers, references,
timeline and Why show; its trigger label ("when CanFire changes") is a detail in the tooltip and hover. The key still
identifies the block: two reactions with the same trigger and entity set are still an error (RP036), and creating a
reaction from the graph or the Insert panel opens the existing block for its key, whatever it is called (the graph
nodes carry `key`); a new one asks for a name. A reaction's file is named after the reaction, like any declaration, so
renaming a variable no longer moves reaction files. `void On(...)` still compiles as an unnamed reaction that goes by its
key and label (tests use it for brevity), but the demo names all thirteen: Move, ShipControl, Collisions, ShipCrash,
Swallow, ExpireBullets, FireBullets, ScoreAndSplit, LoseLife, SpawnShip, StartWave, PlaceBlackHole, Restart. RP042
(reactions have no names) is gone; calling a reaction is still RP020.

**D102. Triggers are the top level.** By convention, everything entering a reaction is drawn with its trigger highest:
the trigger's line takes the top port on the reaction's left side (above other inputs, and above the "+N out of view"
stub), and the trigger's source node is placed above the highest of the reaction's other inputs. The layout first pulls
trigger sources up and other inputs down, then enforces the rule: each trigger source is lifted above the reaction's
other inputs, and what is above it in its column moves up while what is below moves down. Checked on every node as the
center at 1°, 2°, 3° and 5°, with the frame hubs grouped and not, and on the whole program.

**D103. Conveyor belts instead of glow.** Lines no longer glow with use. A connection that triggers updates carries one
dot per update, moving at a steady speed (140 px/s) from the variable into what it updates: a trigger (one dot per
change, or per write for `Written`), a definition recomputing from what it read, and a `Next` trigger (its dot waits at
the frame boundary, D99). A line that fires now and then shows the odd dot; one that fires every frame shows a closely
spaced stream, so the spacing tells how many updates it gets. Two dots never travel closer than 7 px (updates closer
than that, above about 20 a second, merge into one, so a full belt means "at least that often"), and a line carries at
most 160. Reads and writes do not move. Lines into the inspected node keep full strength; the rest, and their dots, are
faded. With reduced motion nothing moves; node heat and pulses are unchanged.

**D104. Assignment lines carry current.** Replaces D103 (requested after it). Triggers no longer send dots; assignments
do, and as a current rather than packets. Every line that assigns a variable (a write, set or add) is drawn with a
string of dots 9 px apart, always present. They move as fast as that variable is being assigned along that line, over
the last two seconds: an assignment that is not happening stands still (the dots stay where they are), one made every
frame flows. Speed is 16 px/s per doubling of (1 + writes per second), at most 150 px/s, so one write a second creeps
and hundreds a second (one per entity, every frame: `Move` assigns `Position` about 325 times a second) flow fast without
blurring. The rate counts every write, one per entity for a component; the live messages now say how many writes each
(reaction, variable) pair made per frame (`writeCounts`). In the reactions-only view, a line from a writer to a reader
carries the current of the write it stands for. Dots keep their place across redraws. Triggers, reads and definitions
do not flow; a `Next` trigger keeps its pulse (D99). With reduced motion, or while viewing a past frame, nothing moves.

**D105. Written triggers carry current too, and the dots are easy to see.** Extends D104 (requested after it). Besides
assignments, a `Written<T>` trigger line carries current, flowing at the rate its variable is written (the reaction runs
on every write): `DeltaTime` into every per-frame reaction flows at about 60 writes a second. Change triggers, reads and
definitions still do not flow. The dots were barely visible, worst on the lines touching the inspected node, which are
drawn thick in the same hue: a dot is now 5.5 px wide (4.5 px on faded context lines), 13 px apart, a little brighter
than its line, and sits on a ring in the background color, so it stands out from its own line.

**D106. Column order: fewest crossings, then triggers on top, then most changed on top.** Requested after D105; replaces
the layout's pulls and the trigger lift of D102. Each column's blocks are ordered by three rules, the earlier always
winning: (1) as few crossing lines as possible; (2) a reaction's trigger above the other things entering it (D102 is
kept, below crossings); (3) the most often changed at the top: variables by changes per second, reactions by runs per
second. The order is chosen whenever a view is laid out (a new selection, degree, fold or graph), from the rates then,
and kept while the view stays, so blocks do not shuffle under the pointer; when not live, every rate is 0 and rule 3
does nothing.

Crossings are counted on the lines as the router draws them (shared lanes, channels, return trays), because a
straight-line estimate did not predict them: an ordering search on straight lines cut the estimate from 906 to 522 over
the views below, but the drawn crossings only from 963 to 944, and made the whole program worse. So each candidate
layout (that ordering search, and the earlier pull layout) is routed and scored, the best kept, and then refined by
swapping neighbors in a column while that lowers the score, within 180 ms (600 ms for views of more than 30 blocks).
The router's lane search now stops once no farther height can beat the best it has (same routes, 54 → 10 ms on the
whole program), so the refinement gets more tries.

Measured on the demo, every block as the center at 1°, 2° and 3° plus the whole program (154 views): drawn crossings
922 → 816, no view worse, 27 better; away from the whole program 197 → 110. The whole program goes 725 → about 700:
swapping neighbors levels off near 680 even given seconds, so fewer would need a different router. Reactions whose
trigger is not on top: 46 → 33 (those that remain would cost a crossing). Pairs with the less often changed block above
the more often changed one: 196 → 64 of 286.

**D107. A side panel without tabs, and a list of variables and reactions.** Requested after D106. The Code /
References / Variables / Why tabs are gone. The side shows the code when a reaction is selected (or code is opened from
anywhere: a list row, a reference line, a hover link, an insert), and otherwise the list: selecting a variable, or a
folded group, shows the list with that row marked. References (clicking a line, Find References) and Why (the why
buttons, W) open on request, each with a "☰ List" button back; while one of them is open, selecting a variable updates it
instead of leaving it. The code panel has the same button.

The list holds variables and reactions, with a Variables / Reactions toggle like the graph's (at least one on,
remembered). It is ranked by default by how often each changes, most first: a variable's changes per second, a
reaction's runs per second, in the column right after the name so a narrow panel still shows it. For a reaction, Type is
its trigger ("each frame, per Position, Velocity"), In counts its triggers and reads, Out its writes; for a variable In
counts what writes or defines it, Out what reads it. The list is rebuilt only when the view changes (a new selection,
degree, fold or graph), when it is opened, or when its toggle, filter or sort change; live messages no longer refresh
it, so rows hold still while you read them. A note says which frame its rates are from.

**D108. Column order fixes: lines into one block do cross, updates count, blocks jump.** Corrects D106 (reported with a
screenshot of `ShipCrash` at 2°, where `DeltaTime` sat near the bottom of its column and its trigger line crossed four
others). Three faults:
- The crossing count skipped every pair of lines entering the same block, and in that view every line entered
  `ShipCrash`, so it scored 0. Now only lines sharing one cable (one source port) are exempt; lines into one block enter
  at different ports and are counted when they cross.
- `DeltaTime` ranked as never changing: it is written every frame, always with the same value. A variable's rate is now
  its writes or changes per second, whichever is more.
- Swapping neighbors could not move a trigger up: it only satisfies the trigger rule once above every other input, so
  each single step looked useless. Refinement now tries moving a block to every other slot in its column (the column
  restacked from its top), keeping the best move, until out of time.

In that view `DeltaTime` is now first in its column with no crossings. Over every block as the center at 1°, 2° and 3°
plus the whole program (154 views), against the earlier pull layout, with the frame hubs grouped (the default): drawn
crossings 743 → 434 (no view worse, 57 better), whole program 370 → 249, reactions whose trigger is not on top 32 → 8,
pairs with the less often updated block above 332 → 131. With the hubs shown: 1292 → 995, triggers not on top 39 → 6.
The D106 figures were taken with the faulty count.

**D109. Reactions only means reactions only.** Revises D95 (reported: variables appeared with only Reactions on). D95
kept defined variables as nodes when variables were hidden, since a definition is computed like a reaction runs; that
broke the toggle. Now with only Reactions on, every variable, defined or not, is a line. A line through a definition
runs from the reactions writing what it is defined from, followed through definitions: `LoseLife` and `Restart` write
`Lives`, `GameOver` is defined from `Lives` and `CanFire` from `GameOver`, so both draw a trigger line into `FireBullets`
labeled with `CanFire`. One line per writer carries every write of it that reaches the read (its current flows with
them, D104). A definition fed by the world (an input, or a grouped hub such as `Time`) draws from the frame start, as an
input does. With only Variables on nothing changed: reactions are lines, definitions are nodes (they are variables).

**D110. Spawn-initialization writes are drawn as assignments.** Revises REACTIONS_SPEC 8.2's "hidden by default"
(reported: in `PlaceBlackHole`, `BlackHole[hole] = true` showed as a read on the left). Writing a component of an entity
the reaction just spawned is an assignment, and is now drawn like one: a write line to the right with its `=` mark and
assignment current (D104), counted in a variable's writers in the list, tooltips and hovers ("sets new entities"). The
analysis still tells them apart (`spawnInit` edges), since they order nothing and trigger nothing this instant, and
References still tag such lines spawn-init. A reaction that reads and initializes the same component (`PlaceBlackHole`
reads `BlackHole.Count`) shows it once, on the right, like any variable it both reads and writes.

**D111. Why is removed; the editor is an overview, a list and an inspector.** Supersedes D69, D70, D83's Why half and D97
(the user did not want it). The why route, `WhyChain`, `SourceSites`, the W key, the why buttons, the why column and the
`ripple:/why/` hover link are gone; History (H6) is retired. What it answered is now read directly:
- **The frame panel** (bottom, resizable) lists every reaction that ran in the frame with what set it off, its time and
  what it wrote; clicking a row shows its helper calls (`/api/frames/{n}/calls?function=`), and the panel holds that frame
  while live play continues.
- **The inspector** (side panel, with back and forward) shows a variable, a component, an entity or a reaction: the value as
  a table (records as fields, changed fields marked with what they were), a chart over time for numbers, the change log with
  who made each change, and its connections. Clicking a block in the graph inspects it.
- **The overview** is the first screen: frame time per reaction, what changes most, watches (several, named, on and off,
  with hit counts), views, problems, and links to the other editors running on ports 5050–5059 (`/api/identity`).
- **`[View]`** (RP046): a string definition holding SVG, drawn in the inspector. It is never computed during frames (not by
  the schedule, priming or spawn updates) but on request by `/api/views/{name}?frame=`, which restores that frame's state
  to evaluate it, as call replay does. Battalion's `MapView` draws the battlefield.
- **Look:** the activity dots on the lines and the orange heat glow are gone. Blocks that ran get a soft blue outline that
  fades; line colors are muted.
- **No `var`** (RP047): Ripple code names its types. Every `var` is an error whose message says which type to write;
  the quick fix writes it (one, or every `var` in the fragment), and `ripple explicit-types <dir>` rewrites a whole
  program. Deconstructions become typed tuples (`foreach ((Entity e, Vector2 p) in Position)`, discards included as
  `Size _`); `ref var` and `out var` are covered. A `var` pattern (`x is var y`) is left alone, since a type there adds
  a null check. The code the fixes generate is typed too. The C# around Ripple (engine, client, tests) follows the
  same rule through `.editorconfig` (IDE0008 as an error, enforced on build).

**D112. Readable graph: staggered sub-columns, ribbon ports, a minimum scale.** Requested: selecting a busy variable
(Supply) framed so much that no name could be read without hovering. Three changes:
- **A minimum scale.** The camera frames the whole view only while names stay about 10 px tall (`MIN_SCALE` 0.9). A
  larger view stays at that scale, centered on the selection, and is panned by dragging (anywhere, blocks and lines
  included; a press that does not move is still a click). The wheel still steps degrees.
- **Staggered sub-columns.** Each degree is still one column. A column of more than five blocks splits into two
  sub-columns, its blocks alternating between them in the column's order and staggered half a row, like rounds in a
  double-stack magazine. Lines into a right-hand block pass through the left sub-column between two of its blocks, and
  lines out of a left-hand block pass through the right one, so each block needs only its band of ports kept clear,
  not its whole height: the column takes about half the height. Sub-columns sit 12 px apart; columns stay at least 24 (cables 5 apart, 10 from the blocks).
  The order (D106) is chosen on single columns, then split. A third sub-column was considered and left out: every
  block's band must stay clear of its neighbors in all the other sub-columns, so it adds width without saving height.
- **Ribbon ports.** A block's lines enter and leave touching, each port as wide as its line (2.8 px for a cause, 1 for a
  read; the widths no longer change with focus), in a band at its middle, and fan out once
  clear of it; a block grows only when that band outgrows it. The `=` / `+` merge marks are gone: a write that adds
  (`+=`) is a dotted line, a write that sets is solid (dashes already mean "next frame").
- **Only lines through the selection.** A read from something upstream of the selection straight to something
  downstream of it is no longer drawn: it does not run through what is being inspected. (Steps of the degree count
  already ran through it; only these reads did not. On battalion at 2 degrees this removes 57 lines around
  EconomyTick, 10 around Strength.)
- **Columns level with the selection.** Columns used to keep their heights from the whole-program layout, which put
  Supply's second-degree columns up to 650 px above or below it. Working outward from the selection, each column now
  moves as one piece to center on what it links to in the next column in (its order is kept). Line casings stop short
  of both ends, so touching lines are not painted over where they meet a block.
- **One width; causes above reads.** Every line is 2 px. Width no longer tells a cause (trigger, write, definition)
  from a read: where lines meet a block, causes enter and leave above reads (a trigger at the very top, D102). Lines
  touch wherever they run together, not only at ports: vertical runs in the channels, lanes passing a column and the
  return trays are all one line-width apart (`TRACK = LINE_W`). Casings are gone, since one would paint over its
  touching neighbors; highlights change color, never width.
- **No floating blocks; pan only when needed; Fit.** Far out (Supply at 6 degrees), a block reached both ways sits on
  its nearer side while the steps that led to it run on the other, so it showed with no lines (NetVehicle and 16
  others). A block no drawn line joins to the selection or a pin is now left out. Panning (and the grab cursor) is on
  only when part of the view is off screen, and stops when an edge of the view reaches the pane's edge. Past All
  (the whole program, names kept readable) the wheel goes one step further, **Fit**: the whole program on screen,
  however small that makes the names. Clear goes straight to Fit.
- **Lines between pins.** With two or more anchors in view (the selection and the pinned blocks), the lines on a path
  of drawn lines, in their direction, from one anchor to another are drawn in color and on top; every other line is
  gray context. With no pins, lines touching the selection are the colored ones, as before.
- **0° between anchors.** With the selection and at least one pinned block (two or more anchors), zooming in past 1°
  reaches **0°**: only what connects them, every shortest path from each anchor to each other along the drawn lines
  (reads included, as for degrees), in the whole program's column order packed together. Zooming in where a pin would
  drop out of view goes straight to 0° instead of refusing. With one anchor, 1° stays the closest view.
- **Degrees out from what connects the anchors.** With two or more anchors, every degree keeps the shortest
  connections between them and adds what is within N degrees of each anchor: 0° is only the connections, 1° adds one
  step out from each anchor, and so on. Pins no longer drop out of view when zooming in, so the refusal is gone.
- **Pills and boxes.** A variable is a pill (straight sides, round ends) and a reaction a box with barely rounded
  corners. The ellipse wasted the room above and below its name and was 18% wider than its text needed.
- **A line has the color of the block it leaves.** Every line out of NewBattle is NewBattle's color, in every view: each
  block's hue is fixed by its place in the program, stepping HUE_STRIDE round the 16-hue wheel. Colors used to be per
  cable and handed out afresh in each view.
- **A line has the color of its end nearer the anchors.** Each block has an exit color and an entry color (the opposite
  side of the wheel). A line is colored by whichever end is fewer degrees from the selection or a pin: lines leaving
  FireTick share its exit color, lines entering it share its entry color, and everything feeding Battle (one degree out)
  shares Battle's entry color. On a tie, the block it leaves. Context lines keep their color too, only fainter.
- **Groups in a column.** Blocks in a column that connect to the same block in the next column in (toward the
  selection) are a group: kept next to each other (a layout score below crossings and the trigger rule, above change
  rate) and stacked closer (CLUMP_GAP 8 instead of NODE_GAP 26; split columns add GROUP_GAP between groups). Owner,
  SimTime, Trench, Sight, CapT, CapF and Threat all feed Battle, so they sit together, apart from MapSeed and MapSettings.
- **Right-click: tap to pin, hold for the menu.** A quick right-click on any block toggles its pin (pin, and again to
  unpin); holding the right button for INSERT_HOLD_MS (300 ms) opens the block's menu instead, without pinning, and
  releasing over an entry picks it. This matches the background, where a tap inserts and a hold opens the insert menu.
  Before, a right-click pinned a reaction but opened the menu on a variable.
- **A tie goes upstream.** A block as many steps upstream of the selection as downstream (Clock reads Impacts and
  writes it) now sits left of the selection, not right, so the step that feeds the selection (Clock assigning Impacts)
  is drawn and the read back is the one left out.
