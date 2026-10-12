using System.Diagnostics;
using System.Numerics;
using Ripple.Builtins;
using Ripple.Runtime;
using Xunit.Abstractions;

namespace Ripple.Tests;

/// <summary>N3: frame traces, pause and step.</summary>
[Collection(TimingCollection.Name)]
public class TraceTests(ITestOutputHelper output)
{
    [Fact]
    public void TraceOrderMatchesTheAnalyzersExecutionOrder()
    {
        using var rt = Demo.Start();
        rt.Frames(30);
        var order = rt.Analysis.Graph.Order.ToList();
        foreach (var trace in rt.Traces)
        {
            Assert.NotEmpty(trace.Listeners);
            foreach (var run in trace.Listeners) Assert.Equal(order.IndexOf(run.Name), run.Order);
            Assert.Equal(trace.Listeners.Select(r => r.Order).Order(), trace.Listeners.Select(r => r.Order));
        }
        // Frame 0 runs every non-sink listener, in order.
        var first = rt.Traces[0];
        Assert.Equal(0, first.Frame);
        Assert.Equal(order.Where(n => !rt.Analysis.Listeners[n].IsSink), first.Listeners.Select(r => r.Name));
    }

    [Fact]
    public void ChangesAreAttributedToTheListenerThatMadeThem()
    {
        using var rt = Run.Start("int A = 0;", "int B = 0;", "int Same = 5;", "Component<float> Heat;",
            "void SetA() { if (Keys.Pressed(Key.Space)) A++; }",
            "void CopyToB() { B = A * 2; Same = 5; }",
            "void Warm(ref float Heat) { Heat += 1; }");
        for (var i = 0; i < 3; i++) rt.SpawnNow(new Dictionary<string, string> { ["Heat"] = "0" });
        rt.Frame();
        var report = rt.Frame(Key.Space);
        var runs = report.Trace!.Listeners.ToDictionary(r => r.Name);

        Assert.Equal(new Dictionary<string, long> { ["A"] = 1 }, runs["SetA"].Changed);
        Assert.Equal(new Dictionary<string, long> { ["B"] = 1 }, runs["CopyToB"].Changed); // Same written but unchanged
        Assert.Equal(new Dictionary<string, long> { ["Heat"] = 3 }, runs["Warm"].Changed);  // three entity values changed
        Assert.Equal(3, runs["Warm"].Entities);
        Assert.Null(runs["SetA"].Entities);
        Assert.All(runs.Values, r => Assert.True(r.DurationMs >= 0));
    }

    [Fact]
    public void DemoHitFrameTraceShowsTheChainOfListeners()
    {
        using var rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frame();
        rt.ClearAsteroids();
        rt.PlaceAsteroid(Demo.AheadOfShip);
        rt.Frame(Key.Space);
        FrameTrace? hit = null;
        for (var i = 0; i < 60 && hit is null; i++)
        {
            var report = rt.Frame();
            if (report.Trace!.Listeners.Any(r => r.Name == "ScoreOnHit" && r.Changed.ContainsKey("Score"))) hit = report.Trace;
        }
        Assert.NotNull(hit);
        var names = hit!.Listeners.Select(r => r.Name).ToList();
        Assert.True(names.IndexOf("BulletHits") < names.IndexOf("ScoreOnHit"));
        var bulletHits = hit.Listeners.Single(r => r.Name == "BulletHits");
        Assert.Equal(1, bulletHits.Changed["AsteroidHits"]);
        Assert.Equal(1, hit.EndOfFrame.EventsEmitted["AsteroidHits"]);
        Assert.Equal(2, hit.EndOfFrame.Spawned);      // the two pieces
        Assert.Equal(2, hit.EndOfFrame.Destroyed);    // the asteroid and the bullet
        Assert.Contains("AsteroidHits", hit.ChangedVariables);
    }

    [Fact]
    public void TheBufferKeepsTheLast600Frames()
    {
        using var rt = Run.Start("int N = 0;", "void Tick() { N = (int)FrameCount; }");
        rt.Frames(650);
        var traces = rt.Traces;
        Assert.Equal(TraceBuffer.DefaultCapacity, traces.Count);
        Assert.Equal(50, traces[0].Frame);
        Assert.Equal(649, traces[^1].Frame);
        Assert.Null(rt.FindTrace(49));
        Assert.Equal(300, rt.FindTrace(300)!.Frame);
    }

    [Fact]
    public void PausedProgramsDoNotAdvance()
    {
        using var rt = Run.Start("int N = 0;", "void Tick() { N = (int)FrameCount; }",
            "void DrawN() { DrawText(N.ToString(), 0, 0, 10, Color.White); }");
        rt.Frames(3);
        rt.Pause();
        var inputsRead = 0;
        var renderer = new RecordingRenderer();
        for (var i = 0; i < 10; i++)
            Assert.Null(rt.Advance(() => { inputsRead++; return InputState.Empty; }, renderer));
        Assert.Equal(3, rt.FrameCount);
        Assert.Equal(2, rt.GetGlobal<int>("N"));
        Assert.Equal(0, inputsRead);                         // input is not applied while paused
        Assert.Equal(10, renderer.Calls.Count(c => c == "Text 2")); // the window keeps showing the last frame

        Assert.False(new Func<bool>(() => { rt.Resume(); return rt.Step(); })()); // step needs a pause
        Assert.NotNull(rt.Advance(() => InputState.Empty));
        Assert.Equal(4, rt.FrameCount);
    }

    [Fact]
    public void SteppingNFramesEqualsRunningNFrames()
    {
        var script = """[ { "frame": 5, "down": ["Up", "Left"] }, { "frame": 40, "pressed": ["Space"] }, { "frame": 60, "down": [] } ]""";

        using var running = Demo.Start(seed: 9);
        var a = InputScript.Parse(script);
        for (var i = 0; i < 90; i++) running.RunFrame(a.StateFor(running.FrameCount));

        using var stepping = Demo.Start(seed: 9);
        var b = InputScript.Parse(script);
        stepping.Pause();
        var stepped = 0;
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
        using var demo = new DemoCopy();
        using var host = ProgramHost.Load(demo.Directory, new RuntimeOptions { ThrowOnListenerError = true });
        var rt = host.Runtime;
        rt.Frames(5);
        rt.Pause();
        var oldProgram = rt.Program;
        demo.Edit("ShipControl", "const float Thrust = 250f;", "const float Thrust = 1000f;");
        Assert.True(host.Reload().Success);

        Assert.Null(rt.Advance(() => InputState.Empty));
        Assert.Same(oldProgram, rt.Program);                 // nothing runs while paused

        var ship = rt.TheShip();
        rt.WithoutGravity();
        rt.SetComponentJson("Velocity", ship, """{"X":0,"Y":0}""");
        rt.Step();
        Assert.NotNull(rt.Advance(() => InputState.Next(rt.Keys, [Key.Up])));
        Assert.NotSame(oldProgram, rt.Program);
        Assert.Equal(1000f / 60f * (1 - 0.6f / 60f), rt.GetComponent<Vector2>("Velocity", ship).Length(), 3);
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
        using var rt = Run.Start("int N = 0;", "void Tick() { N++; }", "void DrawN() { DrawText(N.ToString(), 0, 0, 10, Color.White); }");
        var trace = rt.RunFrame(InputState.Empty, new VsyncRenderer()).Trace!;
        Assert.True(trace.DurationMs < 10, $"frame {trace.DurationMs:F2} ms includes the 20 ms present wait");
        Assert.True(trace.SinkDurationMs < 10, $"sinks {trace.SinkDurationMs:F2} ms include the 20 ms present wait");
    }

    [Fact]
    public void TracingOverheadIsSmall()
    {
        static double Measure(bool tracing)
        {
            using var rt = Demo.Start(seed: 4);
            rt.Tracing = tracing;
            rt.Frames(200); // warm up
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < 2000; i++) rt.Frame(i % 30 == 0 ? [Key.Space] : [Key.Up]);
            return clock.Elapsed.TotalMilliseconds / 2000;
        }

        Measure(true);
        var off = Math.Min(Measure(false), Measure(false));
        var on = Math.Min(Measure(true), Measure(true));
        output.WriteLine($"Per frame: {off:F4} ms without tracing, {on:F4} ms with tracing ({(on / off - 1) * 100:F1}% overhead).");
        Assert.True(on < off * 2 + 0.05, $"Tracing too expensive: {off:F4} ms -> {on:F4} ms per frame");
    }
}
