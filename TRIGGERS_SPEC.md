# Ripple — Functions and Variables

This spec changes Ripple's core model. It supersedes the earlier draft of this file and every part of `SPEC.md`, `EDITOR_SPEC.md`, `CODE_EDITING_SPEC.md`, and `HISTORY_SPEC.md` that conflicts with it. Record deviations in `DECISIONS.md` and track progress in `PROGRESS.md`, as before. Each milestone ends with a passing `dotnet build` and `dotnet test`.

---

## 1. The idea

A Ripple program has exactly two kinds of thing:

- **Variables**, which hold values.
- **Functions**, which run because a variable was written or changed, and which read and write variables.

Every function runs in response to a variable. Nothing runs on its own: there are no frames, phases, sinks, init hooks, or events as separate concepts. The runtime is just **the world**: it writes input variables (time, keys) and reads output variables (the screen). Everything in between is the program.

A function connects to a variable in one of four ways. These are the only edges in the graph:

| Edge | Meaning |
|---|---|
| **on set** (variable → function) | Run once for every write to the variable, even if the value is unchanged. Each write is a happening. |
| **on change** (variable → function) | Run once if the variable's **settled** value at the end of the instant differs from its value at the start. |
| **read** (variable → function) | When the function runs, it uses the variable's value. Never causes a run. |
| **write** (function → variable) | The function sets or adds to the variable. |

Whether a listener cares about every write or only about real changes is a property of the **edge**, not the variable. The same variable can have both kinds of listener. An "event" is simply a variable that something listens to on set.

---

## 2. Instants

An **instant** is everything caused by one batch of world input. In a game, the world writes its inputs once per rendered frame, so there is one instant per frame.

1. **Start.** The world writes the input variables (section 4). The state at this point, including inputs, is the instant's **start snapshot**.
2. **Run.** Functions run in schedule order (section 5). Each run is triggered by a happening or a change.
3. **Settle.** Each variable's settled value is computed once all its writers have run (section 6).
4. **Commit.** Settled values become the new state.
5. **Output.** The world reads the output variables (renders the screen, plays sound).
6. **Structure.** Buffered spawns and destroys are applied. Deferred triggers (section 5.3) are queued for the next instant.

### 2.1 What a function sees

- **Read edges** see the **start snapshot**. A function never sees another function's writes from the same instant through a read. (This is what keeps value reads from creating ordering constraints or cycles.)
- **Trigger parameters** carry the happening or change that caused the run (section 3.3).
- A function sees **its own writes**: after it writes a variable, its later reads of that variable return what it wrote.

---

## 3. Language

### 3.1 Variables

There is one concept of variable, in two shapes:

- **Global**: a field with an initializer. `int Score = 0;`
- **Component**: a table of per-entity variables. `Component<Vector2> Position;` Each entity's entry is its own variable for triggering purposes. The graph shows the component as one node, never individual entities.

Type rules (immutability) are unchanged from `SPEC.md`.

`Event<T>` is removed. Anything that was an event becomes an ordinary variable, global or component, with on-set listeners.

### 3.2 Coming into existence is a change

- In the **first instant**, every global's initializer counts as a write, and every global counts as changed. Functions that should run at startup simply trigger on the variables they depend on.
- When an **entity is spawned**, writes that initialize its components do not trigger anything in the instant they happen (the entity doesn't exist yet). In the **next instant**, each of its initialized components counts as written and changed for that entity.
- After **hot reload**, newly added globals count as written and changed in the next instant. Existing variables don't.
- The built-in `bool Started` is `false` before the first instant and is set to `true` by the world in the first instant, for setup logic that has no natural variable to trigger on.

Destroying an entity does not trigger anything (out of scope for now).

### 3.3 Function signatures

A function's parameters declare its triggers, and optionally the entities it iterates.

**Triggers.** A by-value parameter whose name matches a variable:

| Parameter form | Edge | Value passed |
|---|---|---|
| `T Name` | on change | the settled new value |
| `Changed<T> Name` | on change | `.Old` (start value) and `.New` (settled value) |
| `Written<T> Name` | on set | `.Value` (what was written) and `.Old` (the value it replaced, in the writer's view) |

```csharp
// Runs when the space key goes up or down.
void FireBullets(bool KeySpace) { if (!KeySpace) return; ... }

// Runs once for every hit written, even two identical hits in one instant.
void ShakeCamera(Written<ShipHit> LastShipHit) { ... }

// Runs once per instant if Score settled to a new value.
void PlayScoreSound(Changed<int> Score) { if (Score.New > Score.Old) ... }
```

**Component triggers.** The same forms naming a component, together with an `Entity` parameter, run once per entity whose entry was written (on set) or changed (on change):

```csharp
// Runs once for each asteroid whose Hit was written this instant.
void SplitAsteroids(Entity e, Written<AsteroidHit> Hit) { ... }
```

**Per-entity iteration.** `ref` and `in` component parameters work as today: the function runs once per entity that has all of them. Combined with a global trigger, it runs over all matching entities each time the trigger fires. Combined with a component trigger, they refer to the triggering entity.

```csharp
// The world writes DeltaTime every instant, so on-set fires every frame
// even when the timestep is constant.
void Integrate(Written<float> DeltaTime, ref Vector2 Position, in Vector2 Velocity)
{
    Position = Wrap(Position + Velocity * DeltaTime.Value, ScreenWidth, ScreenHeight);
}
```

**Rules.**

- Every function must have **at least one trigger**. A function with none is an error, since it could never run.
- A function has either **exactly one on-set trigger**, or **one or more on-change triggers**, not both. With several on-change triggers, it runs once if any of them changed, and each parameter holds that variable's settled value.
- On-set: one run per happening, in happening order.
- A trigger parameter whose name matches a variable but whose type doesn't is an error, never a silent helper.

**Helpers.** Methods with a return value, or with parameters that aren't triggers, entities, or components, are pure helpers as before. Helpers are expressions, not functions in the graph sense: they never run in response to anything, and they do not appear in the graph.

### 3.4 Removed

- Sinks, render phase, and drawing-only rules (replaced by the screen variable, section 4).
- Init listeners and the "frame 0" rule (replaced by section 3.2).
- `Previous` and `[Previous]` (reads already see the start snapshot). Keep a warning plus quick fix that removes them.
- `Event<T>`, `Emit`, event `foreach`.
- The `Keys` object (`Keys.Down`, `Keys.Pressed`, `Keys.Released`).
- `helper` and `sink` node kinds, and `previousRead`, `call`, and event edges.

---

## 4. The world

The world is the only thing outside the program. It owns two sets of built-in variables.

**Inputs** (the world writes them at the start of every instant; the program may read and trigger on them, never write them):

- `float Time`, `float DeltaTime`, `long FrameCount`. All three are written every instant, so `Written<...>` on any of them fires every frame. `Time` and `FrameCount` also change every instant.
- One `bool` per supported key: `KeySpace`, `KeyLeft`, `KeyRight`, `KeyUp`, `KeyDown`, `KeyEnter`, and so on. Written every instant; changed when pressed or released.
- `int ScreenWidth`, `int ScreenHeight`, `long RunSeed`, `bool Started`.

**Outputs** (the program writes them; the world reads them after commit):

- `DrawList Screen`. The world resets it to empty at the start of every instant, then renders its settled value. Functions draw by adding to it: `Screen += Circle(center, radius, color)`. `DrawList` is an immutable list of draw commands whose `+` concatenates, so it merges like any additive variable (section 6). The existing drawing built-ins become helpers that return draw commands. Draw order is schedule order; layering beyond that is out of scope.
- `SoundList Sound`, if sound exists or is added: same pattern.

The graph shows inputs and outputs as ordinary variable nodes, with a small badge marking them as world-owned. The world itself is not a node.

`Chaos(keys)` and `Spawn`/`Destroy` are unchanged.

---

## 5. Scheduling

### 5.1 Order

The schedule is a topological sort over **trigger edges only**: if function F writes variable X, and function G triggers on X (set or change), F runs before G. Read edges never create ordering. Writes that only initialize newly spawned entities never create ordering.

Unrelated functions may run in any order, and results must not depend on it (section 6 guarantees this). Use a stable tiebreak (by name) only so traces look the same across runs.

### 5.2 Running

Walk the schedule. For each function:

- **On set**: run once per happening of its trigger variable in this instant, in happening order (schedule order of writers, then write order within each writer). For a component trigger, once per happening per entity.
- **On change**: the topological order guarantees every writer of its trigger variables has finished, so their settled values are known. Run once if any trigger's settled value differs from its start value (per entity for component triggers).
- Then run any per-entity iteration for each such invocation.

### 5.3 Trigger cycles

If F writes X, G triggers on X and writes Y, and F triggers on Y, that is a feedback loop, not an error. The analyzer chooses one edge in the cycle to **defer**: what it carries is delivered at the start of the next instant, right after the world writes inputs. Choose the edge whose deferral breaks the most cycles; break ties by name. Report it as an info diagnostic; the graph draws it dashed.

A deferred on-set edge delivers each happening from the previous instant. A deferred on-change edge delivers a change if the variable's committed value at the end of the previous instant differs from its value at the start of that instant.

---

## 6. Writes and settling

Every function reads the same start snapshot, so writes from different functions must be combined. For each function and each variable it writes, the analyzer classifies the function's effect statically:

- **Add**: every write site for that variable in that function is `+=`, `-=`, `++`, or `--`, on a type with a `+` operator (numbers, `Vector2`, `DrawList`, and similar). The function's effect is the difference it made.
- **Set**: anything else. The function's effect is its final value.

A variable's **settled value** for the instant is:

```
(the last set, in schedule order, if any function set it; otherwise the start value) + every add, in schedule order
```

For numbers and vectors, the order of adds doesn't affect the result. For `DrawList`, it determines draw order.

**Every write is still a happening.** Settling only determines the settled value and on-change triggers. On-set listeners see every individual write, each with the value written and the value it replaced in the writer's own view. Two functions each doing `Score += 100` produce two happenings (each from 0 to 100, as each writer saw it) and one change (0 to 200).

**Set conflicts.** Two or more functions setting the same variable (or the same entity's entry) in one instant is a conflict only if someone cares about the settled value: the variable has on-change listeners or read edges. Variables used purely as happenings (only on-set listeners) may have any number of setters. When a conflict happens, the last set in schedule order wins; the runtime records the conflict and the editor shows it. The analyzer reports an error when two setters share an on-set trigger that fires every instant (e.g. both on `Written<float> DeltaTime`), since one would always lose, and a warning otherwise.

---

## 7. Graph and editor

### 7.1 Graph

- Two node kinds: **variable** and **function**. Variables may show secondary marks (component, world input, world output); functions may show a per-entity mark. These are badges, not node kinds.
- Edges: `onSet`, `onChange`, `read`, `write` (with a `set` or `add` mark), `spawnInit` (faint), and `deferred` (dashed; applies to on-set and on-change edges).
- Graph JSON uses these kinds. Remove all others.

### 7.2 Drawing

- **Variables have three sides.** Writers on the left. On the right, triggered functions (on set and on change) on top, read-only functions below.
- **Trigger edges are heavy.** On-change edges are solid; on-set edges are beaded (a row of small dots), so the difference doesn't rely on color. Read edges are thin. Write edges carry a small `=` or `+` glyph at the arrowhead.
- Control-flow zoom follows trigger and write edges only. Read edges are shown for nodes already in view, never followed.
- `DeltaTime`, `Time`, and `Screen` will have very large fan-in or fan-out. Allow collapsing them into a single "every frame" or "draws" group in the focus view.

### 7.3 Live activity

- An on-set edge pulses once per happening; an on-change edge pulses once per change. Watching `LastShipHit` and `Score` side by side should make the difference obvious.
- Keep the rate limits, heat scale, and reduced-motion rules from `EDITOR_SPEC.md`.

### 7.4 Code panel

- Hovering a trigger parameter shows "runs on every write to X" or "runs when X changes", plus the live rate.
- References: tag each site as on-set trigger, on-change trigger, read, set, add, or spawn-init.
- Quick fixes:
  - Remove a redundant `Previous`.
  - Turn a body read of a variable into a trigger parameter, offering `T`, `Changed<T>`, or `Written<T>`.
  - Convert `foreach` over a former event into a `Written<T>` trigger.
  - For a function with no trigger: offer to add `Written<float> DeltaTime` or a trigger on a variable it reads.

### 7.5 History, timeline, and Why

- The trace records, per instant: inputs written, the schedule, every happening (writer, variable, entity, old and new value as the writer saw it), every invocation and what triggered it, settled values with their set and add contributions, conflicts, and deferred deliveries.
- The timeline's instant detail groups invocations by trigger depth: functions triggered by inputs, then by their writes, and so on, then settle and commit, then outputs.
- The Why tab explains a settled value from its contributions ("Score = 100 + 100 from ScoreOnHit, invoked by LastHit write #1, + 100 from ScoreOnHit, invoked by LastHit write #2"), and explains any invocation by the happening or change that triggered it.
- Replay with edited code and divergence marking continue to work.

---

## 8. Demo migration

Migrate `demo/asteroids`, keeping gameplay identical, including the black hole.

- Every function gets an explicit trigger. Per-frame logic uses `Written<float> DeltaTime`. Key handling triggers on the key variable. Drawing functions trigger on `Written<float> DeltaTime` and add to `Screen`.
- Events become variables with on-set listeners. Hits on asteroids become a component (e.g. `Hit`) written by bullet collision and listened to with `Written<AsteroidHit>` plus `Entity`. Ship hits become a global with on-set listeners, or a component on the ship.
- The HUD and any score or lives reactions use on-change triggers, which is the right fit and should be shown off.
- Remove every `Previous` and every comment that exists only to explain ordering or a cycle.
- Merge functions that set the same variable on the same per-frame trigger. In particular, `Integrate` and `WrapScreen` both set `Position`, so merge them.
- Use `+=` / `-=` for naturally additive writes (recoil, score), so they merge.
- Starting values live only in initializers. Restart logic that resets them uses shared helpers or constants so values aren't duplicated.
- Where start-snapshot reads introduce a one-frame delay that's visible in play, note it in `DECISIONS.md`.

The demo must end with no analyzer errors, no set conflicts during scripted test runs, and no ordering workaround comments.

---

## 9. Milestones

**F1 — Analyzer.** Two node kinds, four edge kinds, set/add classification, trigger parameter forms, component triggers, the at-least-one-trigger rule, the set-xor-change rule, world input and output variables, trigger-only ordering, deferred cycle edges, static conflict detection. Tests: a fixture for each rule and each error, including a type-mismatched trigger, a triggerless function, mixed set and change triggers, set vs add for each operator and for a non-additive type, a three-function cycle with a deterministic deferred edge, two setters on a happenings-only variable (allowed), and two setters on a read variable sharing a per-frame trigger (error).

**F2 — Runtime.** Instants, start snapshot, own-write visibility, happenings, settling, conflicts, deferred delivery, coming-into-existence rules, world inputs and the `Screen` output. Tests:
- Two `+= 100` writes produce two on-set runs and one on-change run with old 0 and new 200.
- Writing the same value fires on-set but not on-change.
- A value that goes 3 → 4 → 3 within an instant (one set then another) fires no on-change.
- A read never sees another function's same-instant write; a trigger parameter does.
- Results are identical under any tiebreak order (run the scheduler with reversed tiebreaks and compare dumped state).
- Spawned entities' components fire on-set and on-change in the following instant, not the current one.
- First-instant initialization fires listeners once; hot reload doesn't refire existing variables.
- Same `--run-seed` and input script give identical state.

**F3 — Demo.** Section 8. Update existing demo tests only where timing must change, and explain each in `DECISIONS.md`.

**F4 — Editor.** Sections 7.1–7.4. Verify in a browser, with screenshots: `Score` shows `ScoreOnHit` as an `add` writer on the left and the HUD as an on-change listener on the right; `KeySpace → FireBullets` is a heavy on-change edge; an on-set edge renders beaded; live mode pulses the on-set edge per hit and the on-change edge once per instant.

**F5 — History and Why.** Section 7.5. Tests: the trace records happenings, contributions, and conflicts; the Why tab's explanation of `Score` after two hits in one instant lists both contributions and the happenings that caused them.

---

## 10. Out of scope

Triggers on entity destruction. Layers or z-order for `Screen` beyond schedule order. Merge operators other than add. Running independent functions in parallel (the model allows it later).
