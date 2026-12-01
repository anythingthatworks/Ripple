# Ripple — Variables, Definitions, Reactions

This spec replaces `TRIGGERS_SPEC.md` entirely, and supersedes every part of `SPEC.md`, `EDITOR_SPEC.md`, `CODE_EDITING_SPEC.md`, and `HISTORY_SPEC.md` that conflicts with it. Record deviations in `DECISIONS.md` and track progress in `PROGRESS.md`, as before. Each milestone ends with a passing `dotnet build` and `dotnet test`.

---

## 1. Principles

1. **A program is variables, and code that connects them.** Nothing else exists: no classes, files, folders, frames, phases, events, sinks, or init hooks as concepts.
2. **Every piece of code runs because a variable changed or was written.** The only source of change outside the program is the world (time, keys), and the only consumer is the world (the screen).
3. **Variables are the only things anyone names.** Code is identified by what it connects, not by a name.
4. **Choices that don't change behavior must not exist. Choices that do must be explicit.** If two programs behave identically, they should have the same representation. If a decision changes behavior, it must be written in the code where it can be seen.

---

## 2. The two kinds of code

Code comes in exactly two kinds, distinguished by whether running it extra times would change anything.

**Definitions** compute a value from other values. Running one twice changes nothing, so it needs no stated trigger: it is recomputed whenever anything it reads changes, like a spreadsheet cell. A definition **lives on the variable it defines**, and a variable has at most one definition.

```csharp
bool GameOver => Lives <= 0;
bool CanFire => KeySpace && !GameOver && Ship.Count > 0;
float Speed(in Vector2 Velocity) => Velocity.Length();     // per entity, see 3.2
```

**Reactions** act: they set or add to variables, spawn and destroy entities. How often they run is part of their behavior, so each has **exactly one explicit trigger**, and it **lives on that trigger**.

```csharp
void On(bool CanFire)          // when CanFire changes
{
    if (!CanFire) return;
    ...spawn a bullet...
}

void On(Written<float> DeltaTime, ref Vector2 Position, in Vector2 Velocity)   // each frame, per moving entity
{
    Position = Wrap(Position + Velocity * DeltaTime.Value, ScreenWidth, ScreenHeight);
}
```

Behavior that seems to need several triggers is expressed as a definition that combines them, plus a reaction on that definition (`CanFire` above).

**Pure helpers** (`Wrap`, `Heading`) remain: named math that reads no variables. They are not code in this sense, never run on their own, and never appear in the graph.

---

## 3. Variables

### 3.1 Kinds of variable

Every variable is one of:

- **State**: a global with an initializer (`int Score = 0;`) or a component (`Component<Vector2> Position;`). Written only by reactions (and the world, for inputs).
- **Defined**: a variable with a definition. Never written by reactions. Writing to a defined variable is an error.

A variable is **global** (one value) or **per entity** (one value per entity). Components and per-entity definitions are per entity.

Type rules (immutability) are unchanged from `SPEC.md`. `Event<T>` is removed; former events become state variables whose listeners trigger on writes.

### 3.2 Definitions

- **Global definition**: a get-only property, expression-bodied or with a block body. `bool GameOver => Lives <= 0;`
- **Per-entity definition**: a method whose parameters are all `in` component parameters, returning a value. `float Speed(in Vector2 Velocity) => Velocity.Length();` defines `Speed` for every entity that has all of the listed components. Other code reads it like a component: `Speed[e]`, `Speed.Has(e)`, `foreach`, or as an `in` parameter.
- Definitions are **pure apart from their reads**: they may not write, spawn, destroy, or draw. The analyzer enforces this.
- A definition reads the **settled** values of what it reads (section 5). Its own value is therefore always consistent with the current instant's settled state.
- **Cycles among definitions are errors.** A loop through time must go through state and a reaction (section 6.3).

### 3.3 Additive definitions

A global definition whose type has a `+` operator may be given in **parts**. Its value is the sum of its parts. A part with `in` component parameters contributes once per matching entity, and those contributions are summed.

```csharp
DrawList Screen => Text($"{Score}", 16, 12, 28, Color.White);
DrawList Screen(in Vector2 Position, in float Radius, in Size AsteroidSize) => Outline(Position, Radius, ...);
```

Parts are keyed by their entity set (the set of `in` components, or none). There is **at most one part per key**, which keeps the representation canonical (section 4.2). Parts sum in a stable order by key; within a per-entity part, by entity id. Layering beyond that is out of scope.

The main use is `Screen` (section 7), but any additive global can be defined in parts.

### 3.4 Coming into existence

- In the **first instant**, every global's initializer counts as a write and a change, and every definition is computed and counts as changed.
- A **spawned entity's** initialized components count as written and changed for that entity in the **next** instant, as do per-entity definitions that start to apply to it.
- After **hot reload**, newly added globals and definitions count as written and changed in the next instant; existing ones don't.
- The world sets `bool Started` to `true` in the first instant.

Destroying an entity triggers nothing (out of scope).

---

## 4. Reactions

### 4.1 Triggers

A reaction's trigger is its single by-value parameter whose name matches a variable:

| Parameter | Runs | Value passed |
|---|---|---|
| `T X` | when X's settled value changes | the new value |
| `Changed<T> X` | when X's settled value changes | `.Old`, `.New` |
| `Written<T> X` | on every write to X, even with an equal value | `.Value`, `.Old` (as the writer saw it) |
| `Next<T> X`, `Next<Changed<T>> X`, `Next<Written<T>> X` | as above, but delivered at the start of the next instant | as above |

- Defined variables can be triggers (`T`, `Changed<T>`, `Next<...>`). `Written<T>` on a defined variable is an error, since definitions are not written.
- **Per-entity triggers**: a trigger naming a per-entity variable, together with an `Entity` parameter, runs once per entity whose value changed (or was written).
- **Iteration**: `ref` and `in` component parameters make the reaction run once per entity that has all of them, each time it is triggered. With a per-entity trigger they refer to the triggering entity.
- A reaction must have **exactly one trigger**. Zero or several is an error. A parameter matching a variable's name with the wrong type is an error.

### 4.2 One block per key

A reaction's **key** is its trigger (variable, kind, and whether it is `Next`) plus its iteration set (the set of `ref`/`in` component parameters, and whether there's an `Entity` parameter).

- **There is at most one reaction per key.** All the code that runs under the same circumstances lives in one block. Two declarations with the same key are an error, with a quick fix that merges them (concatenating bodies in a stable order and reconciling parameter lists).
- Within a block, statements run in the order written.
- Reactions have **no names**. In C#, every reaction is declared as `void On(...)`. The compiler gives each one a unique internal name, so overloads with clashing signatures are fine.
- The editor labels a reaction from its key: "when CanFire changes", "on every LastHit write", "each frame" (for `Written<float> DeltaTime`), "next frame, when Blink changes", and appends the iteration set ("per Position, Velocity", abbreviated to a single tag component such as "per BlackHole" when one is present).

### 4.3 What a reaction sees

- **Reads see the start of the instant.** A reaction never sees another reaction's writes from the same instant through a read, including reads of defined variables (which also show their start-of-instant values when read by a reaction).
- **The trigger parameter** carries the settled value of the trigger (or the written value, for `Written`).
- **A reaction sees its own writes.**

---

## 5. Instants

An **instant** is everything caused by one batch of world input; in a game, one per rendered frame.

1. **Start.** The world writes its inputs. Deferred (`Next`) deliveries from the previous instant are queued first. The state now is the **start snapshot**.
2. **Run.** Reactions run in schedule order (5.1), once per triggering happening or change.
3. **Settle.** Each state variable's settled value is computed from its writers (5.2). Definitions are recomputed as their inputs settle.
4. **Commit.** Settled values become the new state.
5. **Output.** The world renders `Screen` and reads any other outputs.
6. **Structure.** Buffered spawns and destroys are applied. `Next` deliveries for the next instant are recorded.

### 5.1 Schedule

A topological sort over **cause edges**: a reaction that writes X runs before a reaction triggered by X (directly or through definitions that read X). Reads never order anything. Spawn-initialization writes never order anything. `Next` triggers never order anything.

Unrelated reactions may run in any order, and results must not depend on it. A stable tiebreak (by key) exists only so traces look the same across runs.

A trigger loop without a `Next` link is a **compile error** (6.3).

### 5.2 Writes and settling

For each reaction and each state variable it writes, the analyzer classifies the effect:

- **Add**: every write site for that variable in that reaction is `+=`, `-=`, `++`, or `--`, on a type with a `+` operator. The effect is the difference the reaction made.
- **Set**: anything else. The effect is the reaction's final value.

Settled value: the last set in schedule order (or the start value if none), plus every add.

Every write is still a **happening** for `Written` triggers, with the written value and the old value as the writer saw it. Settling determines only the settled value and change triggers.

**Set conflicts**: two reactions setting the same variable (or entity value) in one instant, when the settled value matters (the variable has change triggers, definitions that read it, or reactions that read it). The last set wins; the runtime records the conflict and the editor shows it. Variables used only as happenings may have any number of setters. Since reactions with the same key are one block, two setters on the same per-frame trigger are impossible by construction; the analyzer warns when two different keys set the same variable and can fire together.

---

## 6. Next frame

### 6.1 Meaning

A `Next` trigger delivers its change or happening at the start of the following instant instead of the current one. It's how time enters a loop: each lap costs one instant, so a loop can never run away within a frame and becomes something that unfolds over time (a blink, a state machine, a feedback controller).

### 6.2 Delivery

- `Next<T>` / `Next<Changed<T>>`: delivered if the variable's committed value at the end of the previous instant differs from its value at that instant's start. The parameter carries the committed value.
- `Next<Written<T>>`: each happening from the previous instant is delivered, in order.

### 6.3 Loops must be broken explicitly

Which link in a loop waits a frame changes behavior, so by principle 4 it must be written in the code, never chosen by the analyzer.

- A trigger loop (X → reaction → Y → reaction → X, possibly through definitions) with no `Next` link is an error. The diagnostic lists the loop and offers one quick fix per link, each converting that link's trigger to `Next<...>` and describing what will now happen a frame later.
- A loop through definitions only is an error with no `Next` fix (3.2).

---

## 7. The world

**Inputs** (written by the world at the start of every instant; programs may read and trigger on them, never write them):

- `float Time`, `float DeltaTime`, `long FrameCount`, all written every instant. With a fixed timestep `DeltaTime` never changes value, so per-frame code triggers on `Written<float> DeltaTime`.
- One `bool` per supported key (`KeySpace`, `KeyLeft`, `KeyRight`, `KeyUp`, `KeyDown`, `KeyEnter`, ...), written every instant.
- `int ScreenWidth`, `int ScreenHeight`, `long RunSeed`, `bool Started`.

**Outputs:**

- `DrawList Screen`, an additive defined variable (3.3). The world renders its value after commit. The drawing built-ins become pure helpers returning draw commands; `DrawList` concatenates under `+`.
- Sound, if present, follows the same pattern.

`Chaos(keys)`, `Spawn`, and `Destroy` are unchanged.

---

## 8. Graph

### 8.1 Nodes

Two node kinds:

- **Variable**: an oval.
- **Reaction**: a rectangle, labeled from its key (4.2).

Definitions are **not nodes**. A defined variable is a variable whose incoming edges come directly from the variables its definition reads. Additive definition parts are shown on hover and in the code panel, not as separate nodes.

**Per-entity is a stack.** A per-entity variable (component or per-entity definition) is drawn as three overlapping ovals; a reaction that runs per entity (iteration or per-entity trigger) is drawn as three overlapping rectangles.

- The stack is always three layers. It never reflects the number of entities; live counts go in the label or tooltip.
- Edges attach to the front layer.
- Activity (heat, pulses) tints the front layer only.

**World inputs** sit in the leftmost column of the layout and **outputs** in the rightmost. No badge is needed.

### 8.2 Edges

| Edge | From → to | Drawn |
|---|---|---|
| trigger | variable → reaction | heavy |
| defines | variable → defined variable | heavy |
| write | reaction → variable | heavy, with `=` (set) or `+` (add) at the arrowhead |
| read | variable → reaction | thin |
| next | variable → reaction (a `Next` trigger) | heavy, dashed |

Spawn-initialization writes are hidden by default and listed in hover and References. Remove all other edge and node kinds from the graph JSON.

Heavy means **causes** (it can make something run or change this instant). Thin means **uses** (the value as of the start of the instant). Dashed means **next frame**.

### 8.3 Legend

Exactly these entries, shown as a one-line strip that can be collapsed behind a "?":

- variable (oval) · per-entity variable (stacked ovals)
- reaction (rectangle) · per-entity reaction (stacked rectangles)
- causes (heavy) · uses (thin) · next frame (dashed)

Activity colors stay unlabeled. Nothing else may need a legend entry; if a future feature does, it must use a label, position, or tooltip instead.

### 8.4 Derived groups

Groups are never declared. For every component used as a tag or kind (for example `BlackHole`), the editor derives a group: every reaction that iterates over it or is triggered by it, every reaction that spawns entities with it, and every definition (or definition part) with it as an `in` parameter.

- The graph can fold a group into a single stacked node named after the component, with its edges in and out, and expand it again.
- Pinning the component shows the group's contents.
- Groups may overlap (a reaction that pulls asteroids toward black holes belongs to both groups).

---

## 9. Editor

### 9.1 Code panel

- Hovering a trigger parameter shows its meaning ("runs when X changes", "runs on every write to X", "runs at the start of the next frame when X changes") and its live rate.
- Hovering a defined variable shows its definition and current value; for additive definitions, each part and its contribution.
- **Creating code** happens through the graph (right-click a variable: "react to changes", "react to every write", "define this") or by typing. Opening "react to changes of X, per Position" opens the existing block for that key if there is one, otherwise a new one. Users never need to decide where code goes.
- References: tag each site as trigger, next trigger, defines, read, set, add, or spawn-init.

### 9.2 Quick fixes

- Merge two reactions with the same key.
- Break a trigger loop at a chosen link with `Next`.
- Convert a reaction whose body only computes and sets one variable from its reads into a definition.
- Turn a body read of a variable into the reaction's trigger (offering `T`, `Changed<T>`, `Written<T>`).
- For a reaction with several apparent triggers: extract a definition that combines them and react to that.
- Remove a redundant `Previous`.

### 9.3 History, timeline, Why

- The trace records, per instant: inputs, `Next` deliveries, the schedule, every happening, every reaction invocation and its trigger, settled values with set and add contributions, definition recomputations, and conflicts.
- Timeline detail groups invocations by trigger depth, starting with `Next` deliveries, then input-triggered reactions, then those they cause, then settle, commit, and output.
- The Why tab explains a value through definitions ("GameOver is true because Lives is 0"), through settling ("Score = 100 + 100 from on every LastHit write, per Asteroid ..."), and across `Next` links ("because Blink changed last frame, frame 811").
- In live mode, a pulse on a `Next` edge travels halfway, waits at the frame boundary, and then continues.
- Everything that showed function names now shows reaction labels.

---

## 10. Storage

The program stays a flat directory, one declaration per file.

- A state variable's file is named after the variable.
- A definition's file is named after the variable it defines; additive parts are named after the variable plus their entity set (e.g. `Screen per Position Radius AsteroidSize.cs`).
- A reaction's file name is derived from its key by the toolchain (e.g. `on Written DeltaTime per Position Velocity.cs`). Users don't name or rename reaction files. When a reaction's key changes, the file is renamed automatically.
- Pure helpers keep their names.

---

## 11. Demo migration

Migrate `demo/asteroids`, keeping gameplay identical, including the black hole.

- Values that are pure functions of other values become definitions: at least `GameOver`, a `CanFire`-style firing condition, asteroid radius from size, ship invulnerability as a boolean, and HUD values.
- Everything that draws becomes a part of `Screen`.
- Former functions sharing a key merge into one block. In particular, the old `Integrate` and `WrapScreen` become one per-frame block per `Position, Velocity`.
- Former events become state variables with `Written` triggers; asteroid hits become a per-asteroid component written on collision.
- Additive writes (score, recoil) use `+=` / `-=`.
- The black hole is enabled from wave 2 by a reaction to `Wave` that spawns it; nothing else knows about waves. Its derived group must fold cleanly in the graph.
- Remove every `Previous` and every comment that exists only to explain ordering or cycles. Any remaining trigger loop is broken with an explicit `Next`, with a comment saying why the delay is right.
- Starting values live only in initializers; restarting reuses them through shared constants or helpers.
- Note in `DECISIONS.md` any one-frame timing change that is visible in play.

The demo must end with no analyzer errors, no set conflicts during the scripted test runs, and no function names anywhere in the source.

---

## 12. Milestones

**M1 — Analyzer.** Definitions (global, per-entity, additive parts), reactions with one trigger, keys and the one-block-per-key rule, `Next`, world variables, set/add classification, cause-edge schedule, loop errors with per-link fixes, definition-loop errors, conflict warnings, graph JSON with the new node and edge kinds, derived groups. Tests: a fixture per rule and per error, including writing a defined variable, a definition with a side effect, a definition loop, a reaction with no trigger and with two, a type-mismatched trigger, two reactions with the same key, a trigger loop through a definition, a loop with an explicit `Next` (accepted), two additive parts with the same key, and a derived group for a tag component.

**M2 — Runtime.** Instants, start snapshot, settled definitions, additive definition sums, happenings, settling, conflicts, `Next` delivery, coming-into-existence rules, `Screen`. Tests:
- A definition reflects its inputs' settled values in the same instant, and a reaction reading it sees the start-of-instant value.
- A reaction triggered by a definition runs in the same instant its inputs change.
- Two `+= 100` writes from different keys give two `Written` runs and one change from 0 to 200.
- A `Next` link delivers exactly one instant later, and a self-toggling `Next` loop alternates every frame.
- Results are identical under reversed tiebreaks.
- First-instant and spawn rules fire listeners exactly once.
- Same `--run-seed` and input script give identical state.

**M3 — Demo.** Section 11. Update existing demo tests only where timing must change, and explain each in `DECISIONS.md`.

**M4 — Graph and legend.** Sections 8.1–8.4. Verify in a browser with screenshots: the legend has exactly the seven entries in 8.3; `Position` and the per-frame movement reaction render as stacks; `GameOver` shows heavy edges from `Lives`; the `BlackHole` group folds into one node and expands again; inputs sit leftmost and `Screen` rightmost.

**M5 — Editor and history.** Sections 9 and 10. Verify: creating a reaction from the graph opens the existing block for its key; merging and loop-breaking quick fixes work; the Why tab explains `GameOver` through its definition; a `Next` pulse pauses at the frame boundary.

---

## 13. Out of scope

Chops (generated path views between two variables). Triggers on entity destruction. Z-order for `Screen` beyond key order. Merge operators other than add. Parallel execution.
