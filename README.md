# Ripple

A programming paradigm and tool in which a program has no structure except the data flow between its
variables. A program is a flat directory of C# fragments: variables, listeners that read and write them,
and pure helpers. Execution order, triggering, and how you navigate the code are all derived from the
read/write graph. See [SPEC.md](SPEC.md) for the language, [DECISIONS.md](DECISIONS.md) for interpretation
choices, and [PROGRESS.md](PROGRESS.md) for status.

```csharp
// Score.cs
int Score = 0;

// ScoreOnHit.cs: runs when AsteroidHits changes
void ScoreOnHit()
{
    foreach (var hit in AsteroidHits)
        Score += Points(hit.Size);
}

// Integrate.cs: runs once per entity with a Position and a Velocity
void Integrate(ref Vector2 Position, in Vector2 Velocity)
{
    Position += Velocity * DeltaTime;
}
```

## Usage

Requires the .NET 10 SDK.

```bash
dotnet build
dotnet test
```

Play the demo (arrow keys to steer and thrust, Space to fire, Enter to restart after game over):

```bash
dotnet run --project src/Ripple.Cli -- run demo/asteroids
```

The visual editor at http://localhost:5050 shows the read/write graph with live activity (blocks that ran
light up). You can pause and step frames (F8, F10), scrub any of the last 600 frames, and open a frame in the bottom panel:
every reaction that ran, what set it off, how long it took, what it wrote, and (click a row) the helper calls inside it. The side panel
has an overview (where frame time goes, what changes most, watches, problems, other running editors), a list of every
variable and reaction, and an inspector with back and forward: a value as a readable table with the changed fields marked,
a chart of it over time, every change and who made it, and what reads and writes it. Type `#12` in the search for entity
12, or press Ctrl+K for every command. A `[View] string` definition holding SVG is drawn in the inspector; it is computed
only when shown (live or at any recorded frame), never during play. Edit a function and save, and the game picks up the change
without losing state. See [EDITOR_SPEC.md](EDITOR_SPEC.md).

The code panel knows the language (see [CODE_EDITING_SPEC.md](CODE_EDITING_SPEC.md)):
- completion that leaves out what the rules reject and shows live values;
- parameter hints, and hovers with each name's live state, writers and readers;
- errors as you type, with a strip that says what saving would do to the graph;
- go to definition (F12), find references (Shift+F12), go to any declaration (Ctrl+P), show in graph (Alt+G);
- rename that keeps running state (F2);
- quick fixes, such as breaking a cycle with `Previous`, and extracting an expression into a helper (Ctrl+.);
- formatting (Shift+Alt+F), optionally on save.

```bash
dotnet run --project src/Ripple.Cli -- run demo/asteroids --editor
```

The runtime remembers the last 10 seconds (see [HISTORY_SPEC.md](HISTORY_SPEC.md)):
- The transport bar pauses, steps back and forward (Shift+F10, F10), jumps to the oldest frame or back to live
  (Home, End), and slows time to ½×, ¼× or ⅒× (`[`, `]`).
- The frame strip is a scrubber, and the game window shows each past frame.
- Edit code while scrubbed back and press Play: the recorded input replays with the new code, and the strip marks
  where the new timeline diverges.
- Loop the whole saved timeline (L) while you edit.
- Click into the game window to take control again.
- Replay any frame listener by listener with real values.
- Ask "why is Score 290?" (W, or the Why links): the Why tab follows the answer back through listeners, frames and
  entities to the input that started it.

Debugging behaviour:
- **Entities**: type `#12` in the search box, or click a per-entity variable's count in the list. You see every value of
  that entity at the frame on screen, each with a "why?". Click a variable's name for its change timeline, which says
  what changed each time.
- **The long history**: besides the 600-frame ring, every change of every variable is kept: the last 4096 per variable,
  with its frame, writer and entity. A plan that changes rarely can be traced back minutes.
- **Inside helpers**: in a why chain, open "inside: the helper calls it made". The frame is replayed with every helper
  call recorded: arguments, results, and which reaction run made it. For an entity, it shows only the calls involving it.
  The compiler instruments helpers; normal play pays one field read per call.
- **Watches**: type a bool expression above the list (`Units.Any(u => u.P.Kind == "wait")`). It becomes a
  `[Watch] bool WatchN => ...;` fragment, and live play pauses on the frame it turns true.
- **`Rising X`**: a trigger on a bool becoming true, and not on it becoming false. Reactions that rise on `Phase == 1` and
  `Phase == 2` are known never to meet, so writing the same variables is not a set conflict.

Hosts: a program declares its own inputs and outputs. `[Input]` variables are written only by the host, and those writes
are recorded with the frame, so replay and why chains include them. `[Output]` variables are read by the host. A host
calls `runtime.SetInput(name, value)` inside `Advance`'s input callback and `runtime.GetAs<T>(name)` after it; values
convert between the host's records and the program's by shape (same property names). `ripple run <dir> --serve` is a UDP
game server: it writes connected clients into the `[Input]` named `Clients` and replicates every `[Output]`. Ripple also
runs inside a game engine: call `Embedding.UseSharedFrameworks()` first, so the editor's web server can start in a process
that only loaded the base .NET runtime (`games/battalion-client` does this in Godot).

Randomness is `Chaos(keys)`: a pure function of keys from the game's own logic. A change to one random value leaves
the others alone, and replays match exactly. `RunSeed` is the run's only real entropy: random for each windowed run,
0 headless, and set with `--run-seed N`.

Other commands:

```bash
dotnet run --project src/Ripple.Cli -- graph demo/asteroids
dotnet run --project src/Ripple.Cli -- check demo/asteroids
dotnet run --project src/Ripple.Cli -- run demo/asteroids --headless --frames 600 --input script.json --dump-state out.json
dotnet run --project src/Ripple.Cli -- run demo/asteroids --frames 300 --screenshot-every 60 --screenshot-dir shots
```

## Layout

| Project | Contents |
|---|---|
| `src/Ripple.Builtins` | Types that programs compile against: `Entity`, `Component<T>`, `Event<T>`, `InputState`, `Color`, `ProgramBase` (built-ins) |
| `src/Ripple.Core` | Fragment loading, analyzer, graph, ordering, diagnostics |
| `src/Ripple.Compiler` | Rewriter, generated glue, in-memory compilation, collectible load contexts |
| `src/Ripple.Runtime` | State store, entities, scheduler, hot reload host, Raylib host, input scripts, state dumps, history (snapshots, tape, cursor, loops), sandbox replays, why chains |
| `src/Ripple.Language` | Code intelligence over Roslyn: completion, hovers, live diagnostics, graph preview, navigation, rename, quick fixes, formatting |
| `src/Ripple.Editor` | ASP.NET backend and the single-page editor (`wwwroot`, embedded) |
| `src/Ripple.Cli` | The `ripple` command |
| `tests/Ripple.Tests` | Analyzer, runtime, host, demo, hot reload, editor and language service tests |
| `demo/asteroids` | The demo program |
