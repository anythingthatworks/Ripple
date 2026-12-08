using System.Numerics;
using Ripple.Builtins;
using Ripple.Compiler;
using Ripple.Core;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>A temporary copy of the demo, so tests can edit fragments on disk.</summary>
public sealed class DemoCopy : IDisposable
{
    public string Directory { get; } = System.IO.Directory.CreateTempSubdirectory("ripple-reload-").FullName;

    public DemoCopy()
    {
        foreach (string file in System.IO.Directory.GetFiles(Demo.Directory, "*.cs"))
            File.Copy(file, System.IO.Path.Combine(Directory, System.IO.Path.GetFileName(file)));
    }

    public string Path(string fragment) => System.IO.Path.Combine(Directory, fragment + ".cs");

    public void Edit(string fragment, string from, string to)
    {
        string text = File.ReadAllText(Path(fragment));
        Assert.Contains(from, text);
        File.WriteAllText(Path(fragment), text.Replace(from, to));
    }

    public void Write(string fragment, string text) => File.WriteAllText(Path(fragment), text);

    public void Dispose()
    {
        try { System.IO.Directory.Delete(Directory, true); } catch (IOException) { }
    }
}

/// <summary>M6: hot reload with state preservation and error recovery.</summary>
public class HotReloadTests
{
    private static ProgramHost Load(DemoCopy demo) =>
        ProgramHost.Load(demo.Directory, new RuntimeOptions { RunSeed = 3, ThrowOnListenerError = true });

    /// <summary>Speed gained in one frame of thrust from rest: thrust * dt, then one frame of drag.</summary>
    private static float Expected(float thrust) => thrust / 60f; // ShipControl's drag is commented out

    private static object? Prop(object o, string name) => o.GetType().GetProperty(name)!.GetValue(o);

    /// <summary>The ship's speed gained over one frame of thrust. Gravity is off, so only the thrust counts.</summary>
    private static float ThrustGain(RippleRuntime rt)
    {
        rt.WithoutGravity();
        Entity ship = rt.TheShip();
        rt.SetComponentJson("Velocity", ship, """{"X":0,"Y":0}""");
        rt.Frame(Key.Up);
        return rt.GetComponent<Vector2>("Velocity", ship).Length();
    }

    [Fact]
    public void ChangingThrustTakesEffectAndStateIsPreserved()
    {
        using DemoCopy demo = new DemoCopy();
        using ProgramHost host = Load(demo);
        RippleRuntime rt = host.Runtime;
        rt.Frames(30);
        float before = ThrustGain(rt);
        Assert.Equal(Expected(250), before, 3);

        rt.SetGlobal("Score", 1234);
        Entity ship = rt.TheShip();
        rt.SetComponentJson("Velocity", ship, """{"X":0,"Y":0}"""); // at rest, so the position must survive the swap unchanged
        Vector2 shipPosition = rt.PositionOf(ship);
        List<Entity> asteroids = rt.EntitiesWith("AsteroidSize").ToList();
        List<string> sizes = rt.AsteroidSizes();
        CompiledProgram oldProgram = rt.Program;

        demo.Edit(Demo.ShipControl, "const float Thrust = 250f;", "const float Thrust = 1000f;");
        ReloadResult result = host.Reload();
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        Assert.True(rt.HasPendingSwap);

        // The swap happens at the next frame boundary; state carries over.
        rt.Frame();
        Assert.NotSame(oldProgram, rt.Program);
        Assert.Equal(1234, rt.GetGlobal<int>("Score"));
        Assert.Equal(ship, rt.TheShip());
        Assert.Equal(shipPosition, rt.PositionOf(ship));      // ship was at rest: velocity zeroed above
        Assert.Equal(asteroids, rt.EntitiesWith("AsteroidSize"));
        Assert.Equal(sizes, rt.AsteroidSizes());               // enum values migrated to the new assembly's type
        Assert.Equal(3, rt.GetGlobal<int>("Lives"));

        float after = ThrustGain(rt);
        Assert.Equal(Expected(1000), after, 3);
        Assert.Empty(rt.RuntimeDiagnostics);
    }

    [Fact]
    public void CompileErrorKeepsTheOldCodeRunning()
    {
        using DemoCopy demo = new DemoCopy();
        using ProgramHost host = Load(demo);
        RippleRuntime rt = host.Runtime;
        rt.Frames(10);
        rt.SetGlobal("Score", 77);
        CompiledProgram oldProgram = rt.Program;

        demo.Edit(Demo.ShipControl, "const float Thrust = 250f;", "const float Thrust = 250f +;");
        ReloadResult result = host.Reload();
        Assert.False(result.Success);
        RippleDiagnostic error = Assert.Single(result.Diagnostics, d => d.IsError && d.Fragment == Demo.ShipControl);
        Assert.True(error.Line > 0);
        Assert.Contains(host.AllDiagnostics, d => d.Fragment == Demo.ShipControl);
        Assert.False(rt.HasPendingSwap);

        rt.Frames(5);
        Assert.Same(oldProgram, rt.Program);
        Assert.Equal(Expected(250), ThrustGain(rt), 3);          // still the old behavior
        Assert.Equal(77, rt.GetGlobal<int>("Score"));

        // Fixing the error reloads normally.
        demo.Edit(Demo.ShipControl, "const float Thrust = 250f +;", "const float Thrust = 500f;");
        Assert.True(host.Reload().Success);
        rt.Frame();
        Assert.Equal(Expected(500), ThrustGain(rt), 3);
        Assert.DoesNotContain(host.AllDiagnostics, d => d.IsError);
    }

    [Fact]
    public void RuleViolationIsReportedLikeACompileError()
    {
        using DemoCopy demo = new DemoCopy();
        using ProgramHost host = Load(demo);
        host.Runtime.Frames(3);
        demo.Edit("Wrap", "Vector2 Wrap(Vector2 p, int width, int height)\n{", "Vector2 Wrap(Vector2 p, int width, int height)\n{\n    _ = Score;");
        ReloadResult result = host.Reload();
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == Codes.ImpureHelper && d.Fragment == "Wrap");
    }

    [Fact]
    public void ChangedRecordShapeIsMigrated()
    {
        using DemoCopy demo = new DemoCopy();
        using ProgramHost host = Load(demo);
        RippleRuntime rt = host.Runtime;
        demo.Write("Badge", "record struct Badge(float Glow);\n");
        demo.Write("Badges", "Component<Badge> Badges;\n");
        Assert.True(host.Reload().Success);
        rt.Frames(10);
        Entity ship = rt.TheShip();
        rt.SetComponentJson("Badges", ship, """{"Glow":2.5}""");

        demo.Write("Badge", "record struct Badge(float Glow, int Flashes = 0);\n");
        Assert.True(host.Reload().Success);
        rt.Frame();

        object badge = rt.GetComponent("Badges", ship)!;
        Assert.Equal(rt.Program.FindType("Badge"), badge.GetType());
        Assert.Equal(2.5f, (float)Prop(badge, "Glow")!, 3);
        Assert.Equal(0, (int)Prop(badge, "Flashes")!);
    }

    [Fact]
    public void NewVariablesAreInitialized_RemovedDropped_RetypedReinitializedWithWarning()
    {
        using DemoCopy demo = new DemoCopy();
        using ProgramHost host = Load(demo);
        RippleRuntime rt = host.Runtime;
        rt.Frames(5);
        rt.SetGlobal("Score", 50);
        rt.SetGlobal("Wave", 9);

        demo.Write("Bonus", "int Bonus = 7;\n");
        demo.Write("on KeyB", "void On(bool KeyB)\n{\n    if (KeyB) Score += Bonus;\n}\n");
        demo.Edit("Wave", "int Wave = 0;", "long Wave = 0;");
        demo.Edit("PlaceBlackHole", "void PlaceBlackHole(int Wave)", "void PlaceBlackHole(long Wave)"); // its trigger parameter follows the new type
        demo.Edit("StartWave", "int wave = Wave;", "int wave = (int)Wave;"); // an explicitly typed local needs the cast
        Assert.True(host.Reload().Success);
        rt.Frame();

        Assert.Equal(7, rt.GetGlobal<int>("Bonus"));
        Assert.Equal(50, rt.GetGlobal<int>("Score"));
        Assert.IsType<long>(rt.GetGlobal("Wave"));
        RippleDiagnostic warning = Assert.Single(rt.RuntimeDiagnostics, d => d.Code == Codes.TypeChangedOnReload);
        Assert.Equal("Wave", warning.Fragment);
        Assert.Equal(Severity.Warning, warning.Severity);
        rt.Frame(Key.B);
        Assert.Equal(57, rt.GetGlobal<int>("Score"));

        File.Delete(demo.Path("on KeyB"));
        File.Delete(demo.Path("Bonus"));
        Assert.True(host.Reload().Success);
        rt.Frame();
        Assert.False(rt.State.Globals.ContainsKey("Bonus"));
    }

    [Fact]
    public void FailingInitializerKeepsTheOldProgram()
    {
        using DemoCopy demo = new DemoCopy();
        using ProgramHost host = Load(demo);
        RippleRuntime rt = host.Runtime;
        rt.Frames(5);
        rt.SetGlobal("Score", 99);
        CompiledProgram oldProgram = rt.Program;

        demo.Write("Boom", "int Boom = 1 / Zero();\n");
        demo.Write("Zero", "int Zero() => 0;\n");
        Assert.True(host.Reload().Success);     // compiles fine; fails when binding state
        rt.Frame();
        Assert.Same(oldProgram, rt.Program);
        Assert.Contains(rt.RuntimeDiagnostics, d => d.Code == Codes.ReloadFailed);
        Assert.Equal(99, rt.GetGlobal<int>("Score"));
        rt.Frames(3);
        Assert.Equal(3, rt.GetGlobal<int>("Lives"));
    }

    [Fact]
    public async Task FileWatcherReloadsAutomatically()
    {
        using DemoCopy demo = new DemoCopy();
        using ProgramHost host = Load(demo);
        RippleRuntime rt = host.Runtime;
        rt.Frames(5);
        TaskCompletionSource<ReloadResult> reloaded = new TaskCompletionSource<ReloadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Reloaded += r => reloaded.TrySetResult(r);
        host.StartWatching(debounceMs: 50);

        demo.Edit(Demo.ShipControl, "const float Thrust = 250f;", "const float Thrust = 750f;");
        Task finished = await Task.WhenAny(reloaded.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(reloaded.Task, finished);
        Assert.True((await reloaded.Task).Success);
        rt.Frame();
        Assert.Equal(Expected(750), ThrustGain(rt), 3);
    }
}
