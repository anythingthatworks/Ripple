using System.Diagnostics;
using System.Numerics;
using Ripple.Builtins;
using Ripple.Compiler;
using Ripple.Runtime;
using Xunit.Abstractions;

namespace Ripple.Tests;

/// <summary>Instant traces, pause and step.</summary>
[Collection(TimingCollection.Name)]
public class TraceTests(ITestOutputHelper output)
{
    [Fact]
    public void TraceOrderMatchesTheAnalyzersSchedule()
    {
        using RippleRuntime rt = Demo.Start();
        rt.Frames(30);
        List<string> order = rt.Analysis.Graph.Order.ToList();
        foreach (FrameTrace trace in rt.Traces)
        {
            Assert.NotEmpty(trace.Listeners);
            foreach (ListenerRun run in trace.Listeners) Assert.Equal(order.IndexOf(run.Name), run.Order);
            Assert.Equal(trace.Listeners.Select(r => r.Order).Order(), trace.Listeners.Select(r => r.Order));
            Assert.Equal(trace.Invocations.Select(i => i.Order).Order(), trace.Invocations.Select(i => i.Order));
        }
        // Every per-frame function runs in every instant.
        Assert.All(rt.Traces, t => Assert.Contains(t.Listeners, r => r.Name == "Move"));
    }

    [Fact]
    public void WritesAreAttributedToTheFunctionThatMadeThem()
    {
        using RippleRuntime rt = Run.Start("int A = 0;", "int B = 0;", "int Same = 5;", "Component<float> Heat;",
            "void On(bool KeySpace) { if (KeySpace) A += 1; }",
            "void On(int A) { B = A * 2; Same = 5; }",
            "void On(Written<float> DeltaTime, ref float Heat) { Heat += 1; }");
        for (int i = 0; i < 3; i++) rt.SpawnNow(new Dictionary<string, string> { ["Heat"] = "0" });
        rt.Frame();
        FrameReport report = rt.Frame(Key.Space);
        Dictionary<string, ListenerRun> runs = report.Trace!.Listeners.ToDictionary(r => r.Name);

        Assert.Equal(new Dictionary<string, long> { ["A"] = 1 }, runs["on KeySpace"].Changed);
        Assert.Equal(new Dictionary<string, long> { ["B"] = 1, ["Same"] = 1 }, runs["on A"].Changed); // every write counts
        Assert.Equal(new Dictionary<string, long> { ["Heat"] = 3 }, runs["on Written DeltaTime per Heat"].Changed);               // one per entity
        Assert.Equal(3, runs["on Written DeltaTime per Heat"].Entities);
        Assert.Null(runs["on KeySpace"].Entities);
        Assert.All(runs.Values, r => Assert.True(r.DurationMs >= 0));
        Assert.Contains("B", report.Changed);
        Assert.DoesNotContain("Same", report.Changed);                                                    // written, not changed
    }

    [Fact]
    public void DemoHitTraceShowsHappeningsInvocationsAndContributions()
    {
        using RippleRuntime rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frames(2);
        rt.ClearAsteroids();
        rt.PlaceAsteroid(Demo.AheadOfShip);
        rt.Frame(Key.Space);
        FrameTrace? hit = null;
        for (int i = 0; i < 60 && hit is null; i++)
        {
            FrameReport report = rt.Frame();
            if (report.Trace!.Listeners.Any(r => r.Name == "ScoreAndSplit")) hit = report.Trace;
        }
        Assert.NotNull(hit);

        // BulletHits wrote Hit on the asteroid: one happening; ScoreOnHit and SplitAsteroids ran once each for it.
        Happening write = Assert.Single(hit!.Happenings, h => h.Variable == "Hit");
        Assert.Equal("Collisions", write.Writer);
        InvocationTrace score = Assert.Single(hit.Invocations, i => i.Function == "ScoreAndSplit");
        Assert.Equal("set", score.Trigger);
        Assert.Equal(write.Index, score.Happening);
        Assert.Equal(write.Entity, score.Entity);
        Assert.Single(hit.Invocations, i => i.Function == "ScoreAndSplit" && i.Happening == write.Index);
        InvocationTrace bulletHits = hit.Invocations.Single(i => i.Function == "Collisions");
        Assert.Equal(bulletHits.Depth + 1, score.Depth);

        // Score settled from one add.
        SettledValue settled = Assert.Single(hit.Settled, s => s.Variable == "Score");
        Assert.Equal(0, settled.Start);
        Assert.Equal(20, settled.Settled);
        Assert.Equal("add", Assert.Single(settled.Contributions).Kind);
        Assert.True(settled.Changed);

        Assert.Equal(2, hit.EndOfFrame.Spawned);      // the two pieces
        Assert.Equal(2, hit.EndOfFrame.Destroyed);    // the asteroid and the bullet
        Assert.Contains("Score", hit.ChangedVariables);
        Assert.Empty(hit.Conflicts);
    }

    [Fact]
    public void DeferredDeliveriesAreTraced()
    {
        using RippleRuntime rt = Run.Start("int X = 0;", "int Y = 0;",
            "void On(bool KeySpace) { if (KeySpace) X += 1; }",
            "void On(int X) { Y = X + 1; }",
            "void On(Next<int> Y) { if (Y.Value < 5) X += 1; }");
        rt.Frames(8);
        Assert.Contains(rt.Traces, t => t.Delivered.Any(p => p.OnlyFunction is not null));
        Assert.Contains(rt.Traces, t => t.Invocations.Any(i => i.Trigger.StartsWith("deferred") || i.Trigger == "change"));
    }

    [Fact]
    public void TheBufferKeepsTheLast600Frames()
    {
        using RippleRuntime rt = Run.Start("int N = 0;", "void On(Written<float> DeltaTime) { N = (int)FrameCount; }");
        rt.Frames(650);
        IReadOnlyList<FrameTrace> traces = rt.Traces;
        Assert.Equal(TraceBuffer.DefaultCapacity, traces.Count);
        Assert.Equal(50, traces[0].Frame);
        Assert.Equal(649, traces[^1].Frame);
        Assert.Null(rt.FindTrace(49));
        Assert.Equal(300, rt.FindTrace(300)!.Frame);
    }

    [Fact]
    public void PausedProgramsDoNotAdvance()
    {
        using RippleRuntime rt = Run.Start("int N = 0;", "void On(Written<float> DeltaTime) { N = (int)FrameCount; }",
            "DrawList Screen => Text(N.ToString(), 0, 0, 10, Color.White);");
        rt.Frames(3);
        rt.Pause();
        int inputsRead = 0;
        RecordingRenderer renderer = new RecordingRenderer();
        for (int i = 0; i < 10; i++)
            Assert.Null(rt.Advance(() => { inputsRead++; return InputState.Empty; }, renderer));
        Assert.Equal(3, rt.FrameCount);
        Assert.Equal(2, rt.GetGlobal<int>("N"));
        Assert.Equal(0, inputsRead);                         // input is not applied while paused
        Assert.Equal(10, renderer.Calls.Count(c => c == "Text 2")); // the window keeps showing the last frame (Screen is defined from the settled N)

        Assert.False(new Func<bool>(() => { rt.Resume(); return rt.Step(); })()); // step needs a pause
        Assert.NotNull(rt.Advance(() => InputState.Empty));
        Assert.Equal(4, rt.FrameCount);
    }

    [Fact]
    public void SteppingNFramesEqualsRunningNFrames()
    {
        string script = """[ { "frame": 5, "down": ["Up", "Left"] }, { "frame": 40, "pressed": ["Space"] }, { "frame": 60, "down": [] } ]""";

        using RippleRuntime running = Demo.Start(seed: 9);
        InputScript a = InputScript.Parse(script);
        for (int i = 0; i < 90; i++) running.RunFrame(a.StateFor(running.FrameCount));

        using RippleRuntime stepping = Demo.Start(seed: 9);
        InputScript b = InputScript.Parse(script);
        stepping.Pause();
        int stepped = 0;
        while (stepped < 90)
        {
            Assert.Null(stepping.Advance(() => b.StateFor(stepping.FrameCount))); // idle tick while paused
            Assert.True(stepping.Step());
            Assert.NotNull(stepping.Advance(() => b.StateFor(stepping.FrameCount)));
            stepped++;
        }

        Assert.Equal(StateJson.Dump(running), StateJson.Dump(stepping));
    }

    [Fact]
    public void HotReloadWhilePausedAppliesOnStep()
    {
        using DemoCopy demo = new DemoCopy();
        using ProgramHost host = ProgramHost.Load(demo.Directory, new RuntimeOptions { ThrowOnListenerError = true });
        RippleRuntime rt = host.Runtime;
        rt.Frames(5);
        rt.Pause();
        CompiledProgram oldProgram = rt.Program;
        demo.Edit(Demo.ShipControl, "const float Thrust = 250f;", "const float Thrust = 1000f;");
        Assert.True(host.Reload().Success);

        Assert.Null(rt.Advance(() => InputState.Empty));
        Assert.Same(oldProgram, rt.Program);                 // nothing runs while paused

        Entity ship = rt.TheShip();
        rt.WithoutGravity();
        rt.SetComponentJson("Velocity", ship, """{"X":0,"Y":0}""");
        rt.Step();
        Assert.NotNull(rt.Advance(() => InputState.Next(rt.Keys, [Key.Up])));
        Assert.NotSame(oldProgram, rt.Program);
        Assert.Equal(1000f / 60f, rt.GetComponent<Vector2>("Velocity", ship).Length(), 3); // ShipControl's drag is commented out
    }

    /// <summary>A window host waits for the next display tick when it presents the frame.</summary>
    private sealed class VsyncRenderer : IFrameRenderer
    {
        private readonly RecordingRenderer _inner = new();
        public void BeginDraw() => _inner.BeginDraw();
        public void EndDraw() { _inner.EndDraw(); Thread.Sleep(20); }
        public void ClearBackground(Color color) => _inner.ClearBackground(color);
        public void DrawLine(Vector2 start, Vector2 end, Color color) => _inner.DrawLine(start, end, color);
        public void DrawCircle(Vector2 center, float radius, Color color) => _inner.DrawCircle(center, radius, color);
        public void DrawCircleLines(Vector2 center, float radius, Color color) => _inner.DrawCircleLines(center, radius, color);
        public void DrawTriangleLines(Vector2 a, Vector2 b, Vector2 c, Color color) => _inner.DrawTriangleLines(a, b, c, color);
        public void DrawRectangleLines(int x, int y, int width, int height, Color color) => _inner.DrawRectangleLines(x, y, width, height, color);
        public void DrawPolyLines(Vector2 center, int sides, float radius, float rotationDegrees, Color color) => _inner.DrawPolyLines(center, sides, radius, rotationDegrees, color);
        public void DrawText(string text, int x, int y, int fontSize, Color color) => _inner.DrawText(text, x, y, fontSize, color);
        public int MeasureText(string text, int fontSize) => _inner.MeasureText(text, fontSize);
    }

    [Fact]
    public void WaitingForTheDisplayDoesNotCountAsFrameTime()
    {
        using RippleRuntime rt = Run.Start("int N = 0;", "void On(Written<float> DeltaTime) { N++; }", "DrawList Screen => Text(N.ToString(), 0, 0, 10, Color.White);");
        FrameTrace trace = rt.RunFrame(InputState.Empty, new VsyncRenderer()).Trace!;
        Assert.True(trace.DurationMs < 10, $"frame {trace.DurationMs:F2} ms includes the 20 ms present wait");
        Assert.True(trace.SinkDurationMs < 10, $"drawing {trace.SinkDurationMs:F2} ms includes the 20 ms present wait");
    }

    [Fact]
    public void TracingOverheadIsSmall()
    {
        static double Measure(bool tracing)
        {
            using RippleRuntime rt = Demo.Start(seed: 4);
            rt.Tracing = tracing;
            rt.Frames(200); // warm up
            Stopwatch clock = Stopwatch.StartNew();
            for (int i = 0; i < 2000; i++) rt.Frame(i % 30 == 0 ? [Key.Space] : [Key.Up]);
            return clock.Elapsed.TotalMilliseconds / 2000;
        }

        Measure(true);
        double off = Math.Min(Measure(false), Measure(false));
        double on = Math.Min(Measure(true), Measure(true));
        output.WriteLine($"Per frame: {off:F4} ms without tracing, {on:F4} ms with tracing ({(on / off - 1) * 100:F1}% overhead).");
        Assert.True(on < off * 2 + 0.05, $"Tracing too expensive: {off:F4} ms -> {on:F4} ms per frame");
    }
}
