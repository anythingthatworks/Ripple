## Implement TRIGGERS_SPEC: functions run on variable writes and changes

### What changed
Replaces the frame/phase model with two kinds of thing, variables and functions. A function runs only when a variable it names as a trigger parameter is written (`Written<T> X`, once per write) or changes (`T X` / `Changed<T> X`, once when the settled value differs).

- **Analyzer (F1):**
  - Graph has two node kinds; component, world input/output and per-entity are badges.
  - Edges: `onSet`, `onChange`, `read`, `write` (with a set/add mark), `spawnInit`, plus deferred edges.
  - New rules: RP025 (no trigger), RP026 (trigger type mismatch), RP027 (mixed set/change triggers), RP029 (set conflict), RP030 (deferred feedback loop), RP035 (invalid function shape).
  - `Event<T>`, `Previous`, `Keys` and sinks are removed, with diagnostics (RP031–RP033).
- **Runtime (F2):** new instant engine (`RippleRuntime.Instant.cs`).
  - Reads see the start snapshot; a function sees its own writes.
  - Every write is a happening; values settle as last set (or start value) plus every add.
  - Set conflicts are reported at runtime (RP103); deferred triggers are delivered next instant.
  - The world writes its inputs (time, one bool per key) and draws the `Screen` draw list.
- **Demo (F3):**
  - Every function has a trigger; `Integrate` and `WrapScreen` are merged.
  - Asteroid hits and ship crashes are components (`Hit`, `Crash`); score, lives and wave use `+=`.
  - The HUD is rebuilt only when score, lives or wave change.
- **Editor (F4):**
  - Edge styles: on-change heavy, on-set heavy and beaded, reads thin, deferred dashed; writes carry `=`/`+` marks.
  - Control flow follows triggers and writes only.
  - New "Group frame · draws" toggle folds DeltaTime, Time and Screen into badges.
  - Live pulses: on-set per write, on-change per change.
  - Frame detail grouped by trigger depth; references tagged per use.
  - New quick fixes: add a trigger, turn a read into a trigger, convert an old `Event<T>`.
- **History and Why (F5):** traces record happenings, invocations, contributions and conflicts. Why is built from them; the sandbox replay is removed.

### Why
This implements `TRIGGERS_SPEC.md`, which supersedes the earlier specs where they conflict. Design decisions and deviations are recorded as D76–D87 in `DECISIONS.md`; progress is in `PROGRESS.md`.

### For reviewers
- **Gameplay timing shifts by at most a frame** (D84). For example, thrust moves the ship a frame later, because `Integrate` reads velocity from the start of the frame.
- **Restart now gives 3 lives instead of 4.** Both the first game and restarts use one `StartingLives` constant.
- **Entity ids depend on schedule order** (D81). The reversed-tiebreak test therefore compares state with ids left out.
- **A function can't write its own trigger variable**: the trigger parameter shadows the variable's name (D85).
- **Includes the earlier local commit `ed07ac1` ("UI change")**, which had not been pushed yet.
- `dotnet build` passes; all 304 tests pass. The editor was checked in a browser against the F4/F5 checklist.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
