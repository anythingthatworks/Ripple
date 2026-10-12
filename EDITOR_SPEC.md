# Ripple Editor — Live Flow Overhaul

This spec extends section 7 of `SPEC.md` and supersedes it where they conflict. It has two parts: a small cleanup to do first (part A), then an overhaul that makes the editor show what the program is doing as it runs (part B).

Record any deviation in `DECISIONS.md` and track progress in `PROGRESS.md`, as before. Each milestone ends with a passing `dotnet build` and `dotnet test`.

---

## Ground rule: copy style, never code

Part B names several existing tools as visual references. Take ideas about **look and behavior** from them only. Do not copy, port, or closely paraphrase code, CSS, shaders, or assets from any of them, and do not add any of them as dependencies. Everything in the editor is written from scratch for Ripple. The libraries already in use (dagre, Monaco) stay; Cytoscape is replaced (see B4).

---

## Part A — Cleanup (do first)

### A1. One "Clear" button

- Delete the current **Clear** button (`#clear`) and its handler.
- Rename the **Show all** button to **Clear**.
- The new Clear is a one-shot action, not a toggle: it unpins every variable, collapses all expanded nodes, and shows the whole graph.
- The editor's initial state (on page load, with nothing pinned) is the same as the cleared state: the whole graph. Remove the "Search for a variable…" empty-state hint, or reduce it to a one-line hint that doesn't cover the graph.
- Pinning a variable narrows the view to the focus view, as today.

### A2. Remove lenses

Remove the lens feature entirely, for now:

- UI: the lens dropdown, **Save lens**, **Delete lens**, and **Suggest** (its only output is lenses, so the Louvain grouping code goes too).
- Backend: `GET /api/lenses`, `PUT /api/lenses`, and all reading and writing of `.lenses.json`. Existing `.lenses.json` files are ignored, not deleted. The loader must still tolerate the file's presence in a program directory.
- Tests for lenses and groupings.
- Mentions in `README.md`, `PROGRESS.md`, and the editor's code comments. Add a short `DECISIONS.md` entry saying lenses were removed on request and may return later (git history has the old implementation).

---

## Part B — Live flow overhaul

### B1. Goals

While the game runs, you should be able to look at the graph and tell:

- which listeners are running, and how often;
- which variables are being read and which are being written, and in which direction data is moving;
- the order in which things ran within a frame;
- the exact source lines behind any connection.

And you should be able to pause the program, step one frame at a time, and inspect any recent frame in detail.

### B2. Visual principles

1. **Color means activity.** Node kind is shown by shape and border style only, using neutral tones. Hue is reserved for activity (heat, reads, writes), so color always answers "what is happening right now?"
2. **Left to right is data flow.** Writers sit left of the variables they write; readers sit right. Keep this in every view.
3. **Calm by default.** A program that is idle looks still. Constant activity looks steady, not strobing. Only rare events produce a visible flash.
4. **Code, never instances.** As in `SPEC.md` section 7: the graph comes from source, never shows individual entities, and runtime data appears only as aggregates on top of it.
5. **Never color alone.** Every color distinction also has a second cue (shape, fill, dash, or label).

Visual tone: quiet, dense, and technical, closer to a profiler than a whiteboard. A dark theme by default with a light theme that follows `prefers-color-scheme`. Thin strokes, small type, generous spacing between nodes, no gradients or drop shadows. All colors are defined as CSS custom properties so the theme can be tuned in one place.

### B3. Style references (describe, don't copy)

| Reference | What to take |
|---|---|
| **Sourcetrail** | The selected symbol sits in the center, with connections fanning out on both sides, plus a panel listing every source line that touches the selected symbol. Clicking an edge shows the lines behind that edge. |
| **TouchDesigner** | Wires visibly move while data flows along them and are still when nothing flows. Hovering a node shows how often it has run and how long it took. |
| **React DevTools "highlight updates"** | Activity colors shift with frequency: cool for rare, warm for frequent. Frequent activity reads as heat, not as flashing. |
| **Unreal Blueprint debugger** | Pulses travel along wires as the program executes. Pause and advance one frame. Watched values shown right in the graph. |
| **Tracy profiler** | A frame-time strip colored against a target frame time, and a per-frame timeline of what ran, in order, with durations. |
| **Observable / marimo** | Strict left-to-right dataflow layout; one level of connections at a time around the focus; a searchable variables list showing type, value, and where each variable is written and read. |

### B4. Graph renderer

Replace Cytoscape with a custom SVG renderer that uses dagre (already loaded) for layout, `rankdir` left-to-right. Reason: the activity layer animates markers along edge paths and restyles nodes many times a second, which is simplest with direct control over SVG elements and CSS.

- Pan (drag background) and zoom (wheel / pinch), with a "fit" control.
- Node shapes by kind (keep a consistent mapping): global, component, event, built-in, global listener, per-entity listener, sink, helper. Multi-writer badge, `previousRead` edges dashed, spawn-initialization writes faint (as today).
- Keep node positions stable across re-renders and reloads: nodes that still exist keep their positions; new nodes are placed by layout around them. Do not re-run a full layout on every update.
- Keep every existing interaction: search and pin, click to expand one hop, click a function to edit, reload glow/ghost edges, error markers.
- Animate with one `requestAnimationFrame` loop. Move markers by setting their positions along precomputed edge paths. Do **not** animate `stroke-dashoffset` or other per-edge CSS animations, which get expensive with hundreds of edges.
- Target: 60 fps in the editor with the full Asteroids graph and the game running.

### B5. Activity layer (live mode)

**Heat on nodes.** Each listener has a run rate over a sliding window (about 2 seconds). Map the rate to a heat scale from cool (rare) to hot (every frame), applied as the node's fill tint. Listeners that run every frame (per-entity listeners, anything reading `DeltaTime`) therefore sit at a steady hot color and do not flash. Listeners that have not run in the window are neutral.

**Pulses on rare runs.** When a listener with a low run rate runs, its node pulses once (a brief brightening that decays over about 300 ms). Never pulse any element more than 3 times per second; above that rate, it shows only steady heat. This keeps the display calm and stays within common photosensitivity guidance.

**Variables.** A variable pulses when its value changes (at the same rate cap), and has its own heat from its change rate. Each variable shows a small live label: the value for globals, entity count for components, emits per second for events.

**Markers on edges.** Data direction is shown by small markers moving along edges:

- **Read**: when a listener runs, a marker travels from each variable it reads into the listener. Read markers are hollow rings in the read color.
- **Write**: when a listener actually changes a variable's value, a marker travels from the listener into that variable. Write markers are solid dots in the write color. Writes that leave the value unchanged produce no marker.
- **Previous read**: like a read, but on the dashed edge, in a muted style.
- At most one marker in flight per edge at a time. An edge active every frame shows a steady, slow stream of evenly spaced markers instead of a flood. A rare event shows a single marker.

**Hover tooltip** on any node: kind, type, runs or changes per second, last frame it ran or changed, average run duration (listeners), current value or aggregate (variables), and for per-entity listeners the number of entities processed last frame.

**Reduced motion.** When `prefers-reduced-motion` is set, show heat and value labels but no moving markers and no pulses.

### B6. Frame controls

A control bar with **Pause/Resume** (F8) and **Step** (F10, enabled only while paused). Step advances the program by exactly one frame.

While paused, the game window keeps displaying the last frame, input is not applied to the program, and hot reload still works (a reloaded program takes effect on the next step or on resume). Show the current frame number and paused state in the status area.

### B7. Timeline (bottom panel)

**Frame strip.** One thin bar per recent frame (last ~600 frames, about 10 s), height proportional to frame duration, colored against the 16.7 ms target (within budget, near budget, over budget). It scrolls while running. Click a bar to select that frame.

**Frame detail.** For the selected frame (or the latest frame while running), a horizontal sequence of segments, one per listener that ran, **in execution order**, width proportional to duration with a minimum width so every segment is clickable. Then a segment for the sink phase, then one for end-of-frame work (spawns, destroys, events cleared, with counts). Hover a segment to highlight that listener and its reads and writes in the graph. Click it to open the listener's code.

**Frame view.** Selecting a past frame puts the graph into a still frame view: listeners that ran that frame are highlighted, the rest dimmed; edges that carried a change that frame are drawn solid in the write color, read edges of listeners that ran are drawn in the read color, all without animation. A **Replay** button animates that single frame slowly, one listener at a time in execution order: its read markers arrive, it pulses, its write markers leave, then the next listener. This shows control flow within a frame. A **Live** button returns to live mode.

### B8. Side panel

Tabs: **Code** (Monaco and diagnostics, as today), **References**, **Variables**.

**References** (Sourcetrail-style). For the selected variable: every source line that reads or writes it, grouped by function, each tagged read, write, previous-read, or spawn-init, showing the line's text. Clicking a line opens it in Code at that line. Clicking an edge in the graph shows just that edge's lines.

**Variables** (marimo-style). A searchable, sortable table of all variables: name, kind, type, live value or aggregate, change rate, number of writers, number of readers. Clicking a row pins the variable.

### B9. Backend and runtime changes

**Analyzer: access locations.** Every read, write, and previous-read edge carries the source locations behind it: `locations: [{ fragment, line, column, text }]`, where `text` is the trimmed source line. Collect these from the same `IOperation` walk that finds the access. Calls to helpers keep their own `call` edges and locations.

**Runtime: frame trace.** Keep a ring buffer of the last 600 frames. Per frame record: frame number, total duration, and for each listener that ran: name, position in execution order, duration, entities processed (per-entity listeners), and the variables it changed with change counts. Also record the sink phase duration, and end-of-frame counts (spawned, destroyed, events emitted per event). Values are not stored in the trace. Measure overhead; tracing must stay cheap enough to leave on whenever the editor is attached.

**Runtime: pause and step.** A paused state in which the host stops advancing frames but keeps the window responsive, and a step operation that runs exactly one frame. Stepping N frames must produce the same state as running N frames.

**API.**

- `POST /api/control` with `{ "action": "pause" | "resume" | "step" }`.
- `GET /api/frames` — summaries (frame number, duration) of the frames in the trace buffer.
- `GET /api/frames/{n}` — the full trace for one frame, or 404 if it has left the buffer.
- `WS /api/live` adds, per message: `paused`, `frame`, run counts per listener and change counts per (listener, variable) since the last message, average durations, the frame durations since the last message, and the aggregates described in B5. The client spreads the markers for a message's activity across the interval until the next message, so animation stays smooth at 10 Hz.

### B10. Out of scope

Entity kinds (see `SPEC.md` section 7 in its updated form) are separate work. Rewinding program state to a past frame, breakpoints inside a listener, and a timeline of values over time are not part of this overhaul.

### B11. Milestones

**N1 — Cleanup.** Part A. Tests: lens endpoints return 404; the editor page loads without lens or Suggest controls; Clear unpins, collapses, and shows the whole graph.

**N2 — Access locations, References, Variables.** Analyzer locations for every access form already covered by `AnalyzerTests` (assignment, compound, `++`, struct member, `ref`/`out`, indexer, `foreach`, LINQ, `Emit`, `Spawn` initialization, lambdas, `Previous`). Side panel tabs. Tests on locations for each form.

**N3 — Trace, pause, step.** Ring buffer, control endpoint, frame endpoints, extended live messages. Tests: trace order matches the analyzer's execution order; changed-variable attribution is per listener; stepping N frames equals running N frames (compare dumped state); paused programs do not advance; hot reload while paused applies on step; measured trace overhead noted in `DECISIONS.md`.

**N4 — Renderer and live activity.** B4 and B5. Verify in a browser against the running demo, with screenshots: steady heat on `Integrate`, a single pulse on `ScoreOnHit` when an asteroid is hit, write markers into `Score`, read markers out of `Velocity`, reduced-motion mode, no element pulsing faster than 3 Hz.

**N5 — Timeline and frame view.** B6 and B7. Verify in a browser: select a frame where a bullet hits an asteroid and confirm the frame detail shows `BulletHits` before `ScoreOnHit`, the graph's frame view highlights `AsteroidHits`, and Replay animates the listeners one at a time in order.
