using System.Diagnostics;
using Ripple.Builtins;
using Ripple.Core;
using Ripple.Runtime;
using Xunit.Abstractions;

namespace Ripple.Tests;

/// <summary>H2: snapshots, the tape and the cursor.</summary>
[Collection(TimingCollection.Name)]
public class HistoryTests(ITestOutputHelper output)
{
    internal const string Script = """
        [
          { "frame": 5, "down": ["Left"] },
          { "frame": 20, "down": ["Up"] },
          { "frame": 50, "down": [] },
          { "frame": 52, "pressed": ["Space"] },
          { "frame": 60, "down": ["Right", "Up"] },
          { "frame": 90, "down": [], "pressed": ["Space"] },
          { "frame": 120, "down": ["Left"], "pressed": ["Space"] },
          { "frame": 150, "down": [] }
        ]
        """;

    /// <summary>Runs the demo with the script up to (not including) frame <paramref name="frames"/>.</summary>
    internal static RippleRuntime PlayDemo(int frames, long seed = 3)
    {
        RippleRuntime rt = Demo.Start(seed);
        InputScript script = InputScript.Parse(Script);
        while (rt.FrameCount < frames) rt.RunFrame(script.StateFor(rt.FrameCount));
        return rt;
    }

    [Fact]
    public void RestoringAtKThenRunningToNMatchesAStraightRun()
    {
        using RippleRuntime straight = PlayDemo(180);
        string expected = StateJson.Dump(straight);

        // The state at the end of frame 70 is the start snapshot of frame 71.
        StateSnapshot snapshot = straight.Record(71)!.Snapshot;
        Assert.Equal(71, snapshot.FrameCount);
        straight.Restore(snapshot);
        InputScript script = InputScript.Parse(Script);
        while (straight.FrameCount < 180) straight.RunFrame(script.StateFor(straight.FrameCount));
        Assert.Equal(expected, StateJson.Dump(straight));
    }

    [Fact]
    public void SeekShowsAPastFrameAndHeadComesBack()
    {
        using RippleRuntime rt = PlayDemo(120);
        string headDump = StateJson.Dump(rt);
        StateSnapshot atFifty = rt.StateAt(50)!;

        Assert.True(rt.Seek(50));
        Assert.Equal(PlaybackMode.Paused, rt.Mode);
        Assert.Equal(50, rt.Cursor);
        Assert.Equal(119, rt.Head);
        Assert.Equal(51, rt.FrameCount);                      // the next frame to run
        Assert.Equal(atFifty.Global("Score"), rt.GetGlobal("Score"));
        Assert.False(rt.Seek(500));                           // not recorded
        Assert.False(rt.Seek(-3));

        rt.GoToHead();
        Assert.Equal(PlaybackMode.Live, rt.Mode);
        Assert.Equal(119, rt.Cursor);
        Assert.Equal(headDump, StateJson.Dump(rt));
    }

    [Fact]
    public void StepBackThenStepForwardReproducesTheHash()
    {
        using RippleRuntime rt = PlayDemo(100);
        string head = StateJson.Dump(rt);
        Dictionary<long, ulong> hashes = Enumerable.Range(90, 10).ToDictionary(f => (long)f, f => rt.Record(f)!.Hash!.Combined);
        rt.Pause();
        for (int i = 0; i < 10; i++) Assert.True(rt.StepBack());
        Assert.Equal(89, rt.Cursor);
        for (int i = 0; i < 10; i++)
        {
            Assert.True(rt.Step());                       // behind the head a step is computed from the tape at once
            Assert.Equal(90 + i, rt.Cursor);
        }
        Assert.Null(rt.Advance(() => throw new InvalidOperationException("nothing is pending")));
        Assert.Equal(99, rt.Cursor);
        foreach ((long frame, ulong hash) in hashes) Assert.Equal(hash, rt.Record(frame)!.Hash!.Combined);
        Assert.DoesNotContain(rt.RuntimeDiagnostics, d => d.Code == Codes.Nondeterminism);
        Assert.Equal(head, StateJson.Dump(rt));
    }

    // ---- one test per piece of hidden state the snapshot must carry

    /// <summary>Replays frames f+1..f+n from the cursor at f and checks every recorded hash (no RP102).</summary>
    private static void ReplayFrom(RippleRuntime rt, long frame, int count)
    {
        Assert.True(rt.Seek(frame));
        for (int i = 0; i < count; i++) Assert.True(rt.Step());
        Assert.Equal(frame + count, rt.Cursor);
        Assert.DoesNotContain(rt.RuntimeDiagnostics, d => d.Code == Codes.Nondeterminism);
    }

    [Fact]
    public void HiddenStateKeysOfThePreviousInstant()
    {
        using RippleRuntime rt = Run.Start("int Presses = 0;", "int Releases = 0;",
            "void On(bool KeySpace) { if (KeySpace) Presses++; else Releases++; }");
        rt.Frame();
        rt.Frame(Key.Space);          // frame 1: pressed
        rt.Frame(Key.Space);          // frame 2: held
        rt.Frame();                   // frame 3: released
        rt.Frame();
        Assert.Equal((1, 1), (rt.GetGlobal<int>("Presses"), rt.GetGlobal<int>("Releases")));
        // At the end of frame 1 Space is down: replaying frame 2 must see it held, not pressed again.
        ReplayFrom(rt, 1, 3);
        Assert.Equal((1, 1), (rt.GetGlobal<int>("Presses"), rt.GetGlobal<int>("Releases")));
    }

    [Fact]
    public void HiddenStateCarryOverFromAHostEdit()
    {
        using RippleRuntime rt = Run.Start("int A = 0;", "int B = 0;", "void On(int A) { B = A * 2; }");
        rt.Frames(5);
        rt.SetGlobal("A", 21);         // a host edit between frames 4 and 5: Double runs in frame 5 because of it
        rt.Frames(3);
        Assert.Equal(42, rt.GetGlobal<int>("B"));
        Assert.Single(rt.Record(5)!.HostEdits);
        ReplayFrom(rt, 4, 3);          // frame 5 replays the edit from the tape
        Assert.Equal(42, rt.GetGlobal<int>("B"));

        // Structural changes carry over too: spawns at the end of a frame trigger readers of Entities in the next.
        using RippleRuntime spawner = Run.Start("int Count = 0;", "Component<int> Tag;",
            "void On(Written<float> DeltaTime) { if (FrameCount == 2) { Entity e = Spawn(); Tag[e] = 1; } Count = Tag.Count; }");
        spawner.Frames(6);
        Assert.Equal(1, spawner.GetGlobal<int>("Count"));
        ReplayFrom(spawner, 2, 3);
        Assert.Equal(1, spawner.GetGlobal<int>("Count"));
    }

    [Fact]
    public void HiddenStatePreviousSnapshot()
    {
        using RippleRuntime rt = Run.Start("int X = 0;", "int Lag = 0;", "void On(Written<float> DeltaTime) { Lag = X; X = (int)FrameCount * 3; }");
        rt.Frames(10);
        int lag = rt.GetGlobal<int>("Lag");
        ReplayFrom(rt, 5, 4);
        Assert.Equal(lag, rt.GetGlobal<int>("Lag"));
        Assert.Equal(24, rt.GetGlobal<int>("Lag"));                     // X read in frame 9 is X at the end of frame 8
    }

    [Fact]
    public void HiddenStateNextEntityId()
    {
        using RippleRuntime rt = Run.Start("Component<int> Born;", "void On(Written<float> DeltaTime) { Entity e = Spawn(); Born[e] = (int)FrameCount; }");
        rt.Frames(8);
        List<int> ids = rt.EntitiesWith("Born").Select(e => e.Id).ToList();
        ReplayFrom(rt, 3, 4);
        Assert.Equal(ids, rt.EntitiesWith("Born").Select(e => e.Id).ToList());
        Assert.Equal(ids.Count, rt.Entities.Live.Count);
    }

    [Fact]
    public void HiddenStateAReloadDoesNotRefireExistingVariables()
    {
        using DemoCopy demo = new DemoCopy();
        demo.Write("Runs", "int Runs = 0;");
        demo.Write("on Written Started", "void On(Written<bool> Started) { Runs++; }"); // the first instant only: a reload does not refire existing variables
        using ProgramHost host = ProgramHost.Load(demo.Directory, new RuntimeOptions { ThrowOnListenerError = true });
        RippleRuntime rt = host.Runtime;
        rt.Frames(5);
        Assert.Equal(1, rt.GetGlobal<int>("Runs"));
        demo.Edit(Demo.ShipControl, "const float Drag = 0.6f;", "const float Drag = 0.7f;");
        Assert.True(host.Reload().Success);
        rt.Frames(5);                                                   // the swap happens in frame 5
        Assert.Equal(1, rt.GetGlobal<int>("Runs"));
        Assert.Equal(host.Version, rt.Record(5)!.CodeVersion);
        Assert.Equal(0, rt.Record(4)!.CodeVersion);

        ReplayFrom(rt, 7, 2);                                           // same program
        Assert.Equal(1, rt.GetGlobal<int>("Runs"));
        ReplayFrom(rt, 2, 1);                                           // older code: a hot reload into the past
        Assert.Equal(1, rt.GetGlobal<int>("Runs"));                     // existing variables do not refire
    }

    [Fact]
    public void RestoringASnapshotFromBeforeARecordShapeChangeMigratesIt()
    {
        using DemoCopy demo = new DemoCopy();
        demo.Write("Stats", "record Stats(int Kills);");
        demo.Write("Tally", "Stats Tally = new Stats(0);");
        demo.Write("on Written FrameCount", "void On(Written<long> FrameCount) { Tally = Tally with { Kills = (int)FrameCount.Value }; }");
        using ProgramHost host = ProgramHost.Load(demo.Directory, new RuntimeOptions { ThrowOnListenerError = true });
        RippleRuntime rt = host.Runtime;
        rt.Frames(10);
        demo.Write("Stats", "record Stats(int Kills, int Deaths = 7);");
        Assert.True(host.Reload().Success);
        rt.Frames(2);

        Assert.True(rt.Seek(4));                                        // a snapshot taken under the old record shape
        object tally = rt.GetGlobal("Tally")!;
        Assert.Same(rt.Program.FindType("Stats"), tally.GetType());     // migrated to the current program's type
        Assert.Equal(4, tally.GetType().GetProperty("Kills")!.GetValue(tally));
        Assert.Equal(0, tally.GetType().GetProperty("Deaths")!.GetValue(tally)); // a new field starts at its default
    }

    [Fact]
    public void NondeterminismIsReportedAndStopsPlayback()
    {
        // Lists hash by reference, so a hash set of fresh lists iterates in a different order every time it is built.
        using RippleRuntime rt = Run.Start("ImmutableList<int> Order = ImmutableList<int>.Empty;",
            "void On(Written<float> DeltaTime) { ImmutableHashSet<ImmutableList<int>> set = Enumerable.Range(0, 12).Select(i => ImmutableList.Create(i + (int)FrameCount * 0)).ToImmutableHashSet(); Order = set.Select(s => s[0]).ToImmutableList(); }");
        rt.Frames(6);
        Assert.True(rt.Seek(2));
        rt.Resume();                                                    // playback
        for (int i = 0; i < 3 && rt.Mode == PlaybackMode.Playback; i++) rt.Advance(() => InputState.Empty);
        RippleDiagnostic rp102 = Assert.Single(rt.RuntimeDiagnostics, d => d.Code == Codes.Nondeterminism);
        Assert.Contains("Nondeterminism at frame 3 in Order", rp102.Message);
        Assert.Equal(PlaybackMode.Paused, rt.Mode);
    }

    [Fact]
    public void HistoryKeepsTheLast600FramesAndDescribesThem()
    {
        using RippleRuntime rt = Run.Start("int N = 0;", "void On(Written<float> DeltaTime) { N = (int)FrameCount; }");
        rt.Frames(650);
        HistoryInfo history = rt.History();
        Assert.Equal(50, history.Oldest);
        Assert.Equal(649, history.Head);
        Assert.Equal(649, history.Cursor);
        Assert.Equal(600, history.Frames.Count);
        Assert.All(history.Frames, f => Assert.False(f.Stale));
        Assert.Null(rt.Record(49));
        Assert.Equal(50, rt.Record(50)!.Snapshot.FrameCount);
    }

    [Fact]
    public void RecordingStaysWithinItsBudget()
    {
        static double[] Measure(bool recording)
        {
            using RippleRuntime rt = Demo.Start(4);
            rt.Recording = recording;
            InputScript script = InputScript.Parse(Script);
            for (int i = 0; i < 200; i++) rt.RunFrame(script.StateFor(i % 160));   // warm up
            double[] times = new double[2000];
            for (int i = 0; i < times.Length; i++)
            {
                InputState input = i % 30 == 0 ? InputState.Next(rt.Keys, [Key.Space]) : InputState.Next(rt.Keys, [Key.Up, Key.Left]);
                long start = Stopwatch.GetTimestamp();
                rt.RunFrame(input);
                times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Array.Sort(times);
            return times;
        }

        static double P(double[] sorted, double q) => sorted[(int)(q * (sorted.Length - 1))];
        Measure(true);
        double[] off = Measure(false);
        double[] on = Measure(true);
        (double meanOff, double meanOn) = (off.Average(), on.Average());
        (double p95Off, double p95On) = (P(off, 0.95), P(on, 0.95));
        output.WriteLine($"Per frame: mean {meanOff:F4} ms without recording, {meanOn:F4} ms with (+{meanOn - meanOff:F4}); p95 {p95Off:F4} → {p95On:F4} ms (+{p95On - p95Off:F4}).");
        Assert.True(p95On - p95Off <= 0.3, $"recording adds {p95On - p95Off:F4} ms at p95");

        // The full history (600 records) of the demo, measured as the heap it keeps alive.
        static long Heap()
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            return GC.GetTotalMemory(true);
        }
        long before = Heap();
        using RippleRuntime full = PlayDemo(700, seed: 4);
        long bytes = Heap() - before;
        output.WriteLine($"History of {full.Records().Count} frames: about {bytes / 1024.0 / 1024.0:F1} MB of heap.");
        Assert.Equal(600, full.Records().Count);
        Assert.True(bytes < 64L * 1024 * 1024, $"history uses {bytes / 1024 / 1024} MB");
    }
}
