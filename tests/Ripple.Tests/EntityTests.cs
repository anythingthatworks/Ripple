using System.Numerics;
using Ripple.Builtins;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>Component tables, per-entity functions, buffered spawn and destroy.</summary>
public class EntityTests
{
    private const string Position = "Component<Vector2> Position;";
    private const string Velocity = "Component<Vector2> Velocity;";

    private const string SpawnOnSpace = """
        void On(bool KeySpace)
        {
            if (!KeySpace) return;
            Entity e = Spawn();
            Position[e] = new Vector2(0, 0);
            Velocity[e] = new Vector2(60, 0);
        }
        """;

    private const string Integrate = "void On(Written<float> DeltaTime, ref Vector2 Position, in Vector2 Velocity) { Position += Velocity * DeltaTime.Value; }";

    private static Dictionary<string, string> Comps(params (string Name, string Json)[] values) =>
        values.ToDictionary(v => v.Name, v => v.Json);

    private static string V(float x, float y) => $$"""{"X":{{x}},"Y":{{y}}}""";

    [Fact]
    public void PerEntityFunctionRunsForEachMatchingEntity()
    {
        using RippleRuntime rt = Run.Start(Position, Velocity, Integrate);
        Entity a = rt.SpawnNow(Comps(("Position", V(0, 0)), ("Velocity", V(60, 0))));
        Entity b = rt.SpawnNow(Comps(("Position", V(0, 0)), ("Velocity", V(0, -120))));
        Entity c = rt.SpawnNow(Comps(("Position", V(5, 5))));                 // no Velocity: skipped
        rt.Frames(60);
        Assert.Equal(60f, rt.GetComponent<Vector2>("Position", a).X, 3);
        Assert.Equal(-120f, rt.GetComponent<Vector2>("Position", b).Y, 3);
        Assert.Equal(new Vector2(5, 5), rt.GetComponent<Vector2>("Position", c));
    }

    [Fact]
    public void SpawnedEntitiesAppearNextInstant()
    {
        using RippleRuntime rt = Run.Start(Position, Velocity, SpawnOnSpace, Integrate,
            "int Seen = 0;",
            "void On(Written<float> DeltaTime) { Seen = Position.Count; }");
        rt.Frame(Key.Space);
        Assert.Equal(0, rt.GetGlobal<int>("Seen"));                         // not visible in the spawning instant
        Entity e = Assert.Single(rt.EntitiesWith("Position"));                 // but live once it ends
        Assert.Equal(Vector2.Zero, rt.GetComponent<Vector2>("Position", e)); // Integrate did not touch it yet

        rt.Frame();
        Assert.Equal(1, rt.GetGlobal<int>("Seen"));
        Assert.Equal(1f, rt.GetComponent<Vector2>("Position", e).X, 3);
    }

    [Fact]
    public void SpawningFunctionCanReadBackItsOwnPendingWrites()
    {
        using RippleRuntime rt = Run.Start(Position, "float Read = 0;",
            "void On(Written<bool> Started) { Entity e = Spawn(); Position[e] = new Vector2(4, 0); Read = Position[e].X + (Position.Has(e) ? 1 : 0); }");
        rt.Frame();
        Assert.Equal(5f, rt.GetGlobal<float>("Read"));
    }

    [Fact]
    public void DestroyedEntitiesDisappearAtTheEndOfTheInstant()
    {
        using RippleRuntime rt = Run.Start(Position, "Component<float> Lifetime;", "int SeenDuring = 0;",
            "void On(Written<float> DeltaTime, Entity e, ref float Lifetime) { Lifetime -= 1; if (Lifetime <= 0) Destroy(e); }",
            "void On(Written<float> DeltaTime) { SeenDuring = Lifetime.Count; }");
        Entity e = rt.SpawnNow(Comps(("Lifetime", "2"), ("Position", V(1, 1))));
        rt.Frame();
        Assert.Contains(e, rt.EntitiesWith("Lifetime"));
        rt.Frame();                                                         // Lifetime hits 0: destroyed at the end
        Assert.Equal(1, rt.GetGlobal<int>("SeenDuring"));                   // still visible while the instant ran
        Assert.Empty(rt.EntitiesWith("Lifetime"));
        Assert.Empty(rt.EntitiesWith("Position"));                          // removed from every table
        Assert.DoesNotContain(e.Id, rt.Entities.Live);
    }

    [Fact]
    public void SpawnAndDestroyInTheSameInstantNeverBecomesLive()
    {
        using RippleRuntime rt = Run.Start(Position, "void On(Written<bool> Started) { Entity e = Spawn(); Position[e] = Vector2.One; Destroy(e); }");
        rt.Frames(2);
        Assert.Empty(rt.EntitiesWith("Position"));
        Assert.Empty(rt.Entities.Live);
    }

    [Fact]
    public void RemoveAppliesAtTheEndOfTheInstant()
    {
        using RippleRuntime rt = Run.Start(Position, Velocity, "bool HadAfter = false;",
            "void On(Written<float> DeltaTime) { foreach ((Entity e, Vector2 v) in Velocity) { Velocity.Remove(e); HadAfter = Velocity.Has(e); } }");
        Entity e = rt.SpawnNow(Comps(("Position", V(0, 0)), ("Velocity", V(1, 0))));
        rt.Frame();
        Assert.True(rt.GetGlobal<bool>("HadAfter"));                        // reads see the start of the instant
        Assert.Empty(rt.EntitiesWith("Velocity"));
        Assert.Contains(e, rt.EntitiesWith("Position"));
    }

    [Fact]
    public void AddingAComponentToALiveEntityCommits()
    {
        using RippleRuntime rt = Run.Start(Position, "Component<bool> Tagged;",
            "void On(Written<float> DeltaTime) { foreach ((Entity e, Vector2 p) in Position) if (p.X > 0) Tagged[e] = true; }");
        Entity e = rt.SpawnNow(Comps(("Position", V(1, 0))));
        rt.Frame();
        Assert.Contains(e, rt.EntitiesWith("Tagged"));
    }

    [Fact]
    public void ComponentWritesTriggerPerEntityAndEqualWritesDoNotChange()
    {
        using RippleRuntime rt = Run.Start(Position, "int Changes = 0;", "int Sets = 0;",
            "void On(Written<float> DeltaTime, ref Vector2 Position) { Position = new Vector2(1, 1); }",
            "void On(Entity e, Vector2 Position) { Changes += 1; }",
            "void On(Entity e, Written<Vector2> Position) { Sets += 1; }");
        rt.SpawnNow(Comps(("Position", V(0, 0))));
        rt.SpawnNow(Comps(("Position", V(1, 1))));
        rt.Frame();                     // host spawns count as written and changed; Pin writes both, changing the first
        int changes = rt.GetGlobal<int>("Changes");
        rt.Frames(3);                   // Pin writes the same values: happenings, no changes
        Assert.Equal(changes, rt.GetGlobal<int>("Changes"));
        Assert.True(rt.GetGlobal<int>("Sets") >= 8);
    }

    [Fact]
    public void EntityParameterIsPassed()
    {
        using RippleRuntime rt = Run.Start(Position, "int IdSum = 0;", "void On(Written<float> DeltaTime, Entity e, in Vector2 Position) { IdSum += e.Id; }");
        rt.SpawnNow(Comps(("Position", V(0, 0))));
        rt.SpawnNow(Comps(("Position", V(0, 0))));
        rt.Frame();
        Assert.Equal(3, rt.GetGlobal<int>("IdSum"));
    }

    [Fact]
    public void InputScriptHoldsKeysUntilChanged()
    {
        InputScript script = InputScript.Parse("""
            [ { "frame": 2, "down": ["Left"] },
              { "frame": 4, "pressed": ["Space"] },
              { "frame": 6, "down": [] } ]
            """);
        List<InputState> states = Enumerable.Range(0, 8).Select(f => script.StateFor(f)).ToList();
        Assert.False(states[1].Down(Key.Left));
        Assert.True(states[2].Pressed(Key.Left));
        Assert.True(states[3].Down(Key.Left) && !states[3].Pressed(Key.Left));
        Assert.True(states[4].Pressed(Key.Space) && states[4].Down(Key.Left));
        Assert.False(states[5].Down(Key.Space));
        Assert.True(states[6].Released(Key.Left));
        Assert.False(states[7].Down(Key.Left));
    }
}
