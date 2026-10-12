using System.Numerics;
using Ripple.Builtins;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>M3: component tables, per-entity listeners, buffered spawn/destroy, events, Previous.</summary>
public class EntityEventTests
{
    private const string Position = "Component<Vector2> Position;";
    private const string Velocity = "Component<Vector2> Velocity;";

    private const string SpawnOnSpace = """
        void Spawner()
        {
            if (Keys.Pressed(Key.Space))
            {
                var e = Spawn();
                Position[e] = new Vector2(0, 0);
                Velocity[e] = new Vector2(60, 0);
            }
        }
        """;

    private const string Integrate = "void Integrate(ref Vector2 Position, in Vector2 Velocity) { Position += Velocity * DeltaTime; }";

    private static Dictionary<string, string> Comps(params (string Name, string Json)[] values) =>
        values.ToDictionary(v => v.Name, v => v.Json);

    private static string V(float x, float y) => $$"""{"X":{{x}},"Y":{{y}}}""";

    [Fact]
    public void PerEntityListenerRunsForEachMatchingEntity()
    {
        using var rt = Run.Start(Position, Velocity, Integrate);
        var a = rt.SpawnNow(Comps(("Position", V(0, 0)), ("Velocity", V(60, 0))));
        var b = rt.SpawnNow(Comps(("Position", V(0, 0)), ("Velocity", V(0, -120))));
        var c = rt.SpawnNow(Comps(("Position", V(5, 5))));                 // no Velocity: skipped
        rt.Frames(60);
        Assert.Equal(60f, rt.GetComponent<Vector2>("Position", a).X, 3);
        Assert.Equal(-120f, rt.GetComponent<Vector2>("Position", b).Y, 3);
        Assert.Equal(new Vector2(5, 5), rt.GetComponent<Vector2>("Position", c));
    }

    [Fact]
    public void SpawnedEntitiesAppearNextFrame()
    {
        using var rt = Run.Start(Position, Velocity, SpawnOnSpace, Integrate,
            "int Seen = 0;",
            "void CountThem() { Seen = Position.Count; }");
        rt.Frame(Key.Space);
        Assert.Equal(0, rt.GetGlobal<int>("Seen"));                         // not visible in the spawning frame
        var e = Assert.Single(rt.EntitiesWith("Position"));                 // but live once the frame ends
        Assert.Equal(Vector2.Zero, rt.GetComponent<Vector2>("Position", e)); // Integrate did not touch it yet

        rt.Frame();
        Assert.Equal(1, rt.GetGlobal<int>("Seen"));                         // the structural change triggered CountThem
        Assert.Equal(1f, rt.GetComponent<Vector2>("Position", e).X, 3);
    }

    [Fact]
    public void SpawningListenerCanReadBackItsOwnPendingWrites()
    {
        using var rt = Run.Start(Position, "float Read = 0;",
            "void Make() { if (FrameCount == 0) { var e = Spawn(); Position[e] = new Vector2(4, 0); Read = Position[e].X + (Position.Has(e) ? 1 : 0); } }");
        rt.Frame();
        Assert.Equal(5f, rt.GetGlobal<float>("Read"));
    }

    [Fact]
    public void DestroyedEntitiesDisappearAtEndOfFrame()
    {
        using var rt = Run.Start(Position, "Component<float> Lifetime;", "int SeenDuring = 0;",
            "void Expire(Entity e, ref float Lifetime) { Lifetime -= 1; if (Lifetime <= 0) Destroy(e); }",
            "void Watch() { SeenDuring = Lifetime.Count; }");
        var e = rt.SpawnNow(Comps(("Lifetime", "2"), ("Position", V(1, 1))));
        rt.Frame();
        Assert.Contains(e, rt.EntitiesWith("Lifetime"));
        rt.Frame();                                                         // Lifetime hits 0: destroyed at end of frame
        Assert.Equal(1, rt.GetGlobal<int>("SeenDuring"));                   // still visible while the frame ran
        Assert.Empty(rt.EntitiesWith("Lifetime"));
        Assert.Empty(rt.EntitiesWith("Position"));                          // removed from every table
        Assert.DoesNotContain(e.Id, rt.Entities.Live);
    }

    [Fact]
    public void SpawnAndDestroyInSameFrameNeverBecomesLive()
    {
        using var rt = Run.Start(Position, "void Flash() { if (FrameCount == 0) { var e = Spawn(); Position[e] = Vector2.One; Destroy(e); } }");
        rt.Frame();
        Assert.Empty(rt.EntitiesWith("Position"));
        Assert.Empty(rt.Entities.Live);
    }

    [Fact]
    public void RemoveComponentIsImmediate()
    {
        using var rt = Run.Start(Position, Velocity, "bool HadAfter = true;",
            "void Stop() { foreach (var (e, v) in Velocity) { Velocity.Remove(e); HadAfter = Velocity.Has(e); } }");
        var e = rt.SpawnNow(Comps(("Position", V(0, 0)), ("Velocity", V(1, 0))));
        rt.Frame();
        Assert.False(rt.GetGlobal<bool>("HadAfter"));
        Assert.Empty(rt.EntitiesWith("Velocity"));
        Assert.Contains(e, rt.EntitiesWith("Position"));
    }

    [Fact]
    public void EventsAreVisibleToLaterListenersAndClearedAtFrameEnd()
    {
        using var rt = Run.Start("record Hit(int Points);", "Event<Hit> Hits;", "int Score = 0;", "int Deliveries = 0;",
            "void Fire() { if (Keys.Pressed(Key.Space)) { Hits.Emit(new Hit(10)); Hits.Emit(new Hit(5)); } }",
            "void ScoreOnHit() { foreach (var h in Hits) Score += h.Points; Deliveries++; }");
        rt.Frame();                     // frame 0 runs everything once (no events yet)
        Assert.Equal(1, rt.GetGlobal<int>("Deliveries"));
        rt.Frame(Key.Space);
        Assert.Equal(15, rt.GetGlobal<int>("Score"));
        Assert.Equal(2, rt.GetGlobal<int>("Deliveries"));
        Assert.Equal(0, rt.State.EventQueues["Hits"].Queue.Count);       // cleared
        rt.Frames(3);                   // no new events: ScoreOnHit does not run
        Assert.Equal(15, rt.GetGlobal<int>("Score"));
        Assert.Equal(2, rt.GetGlobal<int>("Deliveries"));
    }

    [Fact]
    public void PreviousGlobalIsLastFramesValue()
    {
        using var rt = Run.Start("int Counter = 0;", "int Seen = -1;",
            "void Tick() { Counter = (int)FrameCount * 10; }",
            "void Look() { if (DeltaTime > 0) Seen = Previous(Counter); }");
        rt.Frame();
        Assert.Equal(0, rt.GetGlobal<int>("Seen"));    // frame 0: the initial value
        rt.Frame();
        Assert.Equal(0, rt.GetGlobal<int>("Seen"));    // Counter was 0 at end of frame 0
        rt.Frame();
        Assert.Equal(10, rt.GetGlobal<int>("Seen"));
        Assert.Equal(20, rt.GetGlobal<int>("Counter"));
    }

    [Fact]
    public void PreviousComponentAndPreviousParameter()
    {
        using var rt = Run.Start(Position, Velocity, Integrate, "Component<float> Moved;",
            "void Measure([Previous] in Vector2 Position, ref float Moved) { Moved = Position.X; }",
            "float Total = 0;",
            "void Sum() { var t = 0f; foreach (var (e, p) in Previous(Position)) t += p.X; Total = t; }");
        var e = rt.SpawnNow(Comps(("Position", V(0, 0)), ("Velocity", V(60, 0)), ("Moved", "0")));
        rt.Frames(3);
        Assert.Equal(3f, rt.GetComponent<Vector2>("Position", e).X, 3);
        Assert.Equal(2f, rt.GetComponent<float>("Moved", e), 3);           // previous frame's X
        Assert.Equal(2f, rt.GetGlobal<float>("Total"), 3);
    }

    [Fact]
    public void PreviousBreaksCycleAtRuntime()
    {
        // Bounce reads last frame's positions and writes Velocity; Integrate reads Velocity and writes Position.
        using var rt = Run.Start(Position, Velocity, Integrate,
            "void Bounce() { foreach (var (e, p) in Previous(Position)) if (p.X > 2.5f && Velocity[e].X > 0) Velocity[e] = -Velocity[e]; }");
        Assert.Equal(["Bounce", "Integrate"], rt.Analysis.Graph.Order);
        var e = rt.SpawnNow(Comps(("Position", V(0, 0)), ("Velocity", V(60, 0))));
        rt.Frames(5);
        // Frames 0-2 move to x=3; frame 3 sees the previous x=3 and turns around (x=2 after frame 3, 1 after frame 4).
        Assert.Equal(-60f, rt.GetComponent<Vector2>("Velocity", e).X);
        Assert.Equal(1f, rt.GetComponent<Vector2>("Position", e).X, 3);
    }

    [Fact]
    public void PreviousEventsAreLastFramesEvents()
    {
        using var rt = Run.Start("Event<int> Pings;", "int Echoes = 0;",
            "void Ping() { if (Keys.Pressed(Key.P)) Pings.Emit(7); }",
            "void Echo() { foreach (var p in Previous(Pings)) Echoes += p; }");
        rt.Frame(Key.P);
        Assert.Equal(0, rt.GetGlobal<int>("Echoes"));
        rt.Frame();
        Assert.Equal(7, rt.GetGlobal<int>("Echoes"));
        rt.Frames(3);
        Assert.Equal(7, rt.GetGlobal<int>("Echoes"));
    }

    [Fact]
    public void ComponentWritesTriggerReadersButEqualWritesDoNot()
    {
        using var rt = Run.Start(Position, "int Reactions = 0;",
            "void Pin(ref Vector2 Position) { Position = new Vector2(1, 1); }",
            "void React() { if (Position.Count >= 0) Reactions++; }");
        rt.SpawnNow(Comps(("Position", V(0, 0))));
        rt.Frame();                     // frame 0: runs; Pin changes the value
        rt.Frame();                     // Pin writes the same value: no change
        rt.Frame();
        Assert.Equal(1, rt.GetGlobal<int>("Reactions"));
    }

    [Fact]
    public void EntityParameterIsPassed()
    {
        using var rt = Run.Start(Position, "int IdSum = 0;", "void Ids(Entity e, in Vector2 Position) { IdSum += e.Id; }");
        rt.SpawnNow(Comps(("Position", V(0, 0))));
        rt.SpawnNow(Comps(("Position", V(0, 0))));
        rt.Frame();
        Assert.Equal(3, rt.GetGlobal<int>("IdSum"));
    }

    [Fact]
    public void InputScriptHoldsKeysUntilChanged()
    {
        var script = InputScript.Parse("""
            [ { "frame": 2, "down": ["Left"] },
              { "frame": 4, "pressed": ["Space"] },
              { "frame": 6, "down": [] } ]
            """);
        var states = Enumerable.Range(0, 8).Select(f => script.StateFor(f)).ToList();
        Assert.False(states[1].Down(Key.Left));
        Assert.True(states[2].Pressed(Key.Left));
        Assert.True(states[3].Down(Key.Left) && !states[3].Pressed(Key.Left));
        Assert.True(states[4].Pressed(Key.Space) && states[4].Down(Key.Left));
        Assert.False(states[5].Down(Key.Space));
        Assert.True(states[6].Released(Key.Left));
        Assert.False(states[7].Down(Key.Left));
    }
}
