using Ripple.Builtins;
using Ripple.Core;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>H4: replaying with new code, divergence and loops.</summary>
public class ReplayTests
{
    private static ProgramHost PlayCopy(DemoCopy demo, int frames)
    {
        ProgramHost host = ProgramHost.Load(demo.Directory, new RuntimeOptions { RunSeed = 3, ThrowOnListenerError = true });
        InputScript script = InputScript.Parse(HistoryTests.Script);
        while (host.Runtime.FrameCount < frames) host.Runtime.RunFrame(script.StateFor(host.Runtime.FrameCount));
        return host;
    }

    private static int PlayToEnd(RippleRuntime rt)
    {
        rt.Resume();
        int frames = 0;
        while (rt.Mode == PlaybackMode.Playback)
            if (rt.Advance(() => throw new InvalidOperationException("playback reads the tape")) is not null) frames++;
        return frames;
    }

    [Fact]
    public void ChangingThrustWhileScrubbedBackDivergesAtTheFirstThrust()
    {
        using DemoCopy demo = new DemoCopy();
        using ProgramHost host = PlayCopy(demo, 120);
        RippleRuntime rt = host.Runtime;
        ulong oldVelocity = rt.Record(80)!.Hash!.Variables["Velocity"];
        Assert.True(rt.Seek(10));
        demo.Edit(Demo.ShipControl, "const float Thrust = 250f;", "const float Thrust = 1000f;");
        Assert.True(host.Reload().Success);

        // Swapped in at the cursor right away; everything after it is the old timeline now.
        Assert.Equal(10, rt.Cursor);
        Assert.Equal(PlaybackMode.Paused, rt.Mode);
        Assert.Equal(host.Version, rt.CodeVersion);
        Assert.All(rt.Records().Where(r => r.Frame > 10), r => Assert.True(r.Stale));
        Assert.All(rt.History().Frames.Where(f => f.Frame > 10), f => Assert.True(f.Stale));
        Assert.Null(rt.Divergence);

        Assert.Equal(109, PlayToEnd(rt));
        Divergence divergence = rt.Divergence!;
        Assert.Equal(20, divergence.Frame);                  // Up is first held at frame 20
        Assert.Contains("Velocity", divergence.Variables);
        Assert.All(rt.Records(), r => Assert.False(r.Stale));
        Assert.All(rt.Records().Where(r => r.Frame is > 10 and < 20), r => Assert.Empty(r.Diverged!));
        Assert.NotEqual(oldVelocity, rt.Record(80)!.Hash!.Variables["Velocity"]);
        Assert.Equal(host.Version, rt.Record(119)!.CodeVersion);
        Assert.True(rt.History().Frames.Single(f => f.Frame == 20).Diverged);
        Assert.DoesNotContain(rt.RuntimeDiagnostics, d => d.Code == Codes.Nondeterminism);
    }

    [Fact]
    public void ACosmeticChangeDoesNotDiverge()
    {
        using DemoCopy demo = new DemoCopy();
        using ProgramHost host = PlayCopy(demo, 90);
        RippleRuntime rt = host.Runtime;
        Assert.True(rt.Seek(30));
        demo.Edit("Screen per Bullet Position", "Color.Yellow", "Color.Orange");
        Assert.True(host.Reload().Success);
        Assert.Equal(59, PlayToEnd(rt));
        Assert.Null(rt.Divergence);
        Assert.All(rt.Records().Where(r => r.Frame > 30), r => Assert.Empty(r.Diverged!));
    }

    [Fact]
    public void SeekingForwardPastStaleFramesRecomputesThem()
    {
        using DemoCopy demo = new DemoCopy();
        using ProgramHost host = PlayCopy(demo, 80);
        RippleRuntime rt = host.Runtime;
        Assert.True(rt.Seek(10));
        demo.Edit(Demo.ShipControl, "const float Thrust = 250f;", "const float Thrust = 900f;");
        Assert.True(host.Reload().Success);
        Assert.True(rt.Seek(60));
        Assert.Equal(60, rt.Cursor);
        Assert.All(rt.Records().Where(r => r.Frame <= 60), r => Assert.False(r.Stale));
        Assert.True(rt.Record(61)!.Stale);
        Assert.Equal(20, rt.Divergence!.Frame);
    }

    [Fact]
    public void TenLoopIterationsWithoutChangesAreIdentical()
    {
        using RippleRuntime rt = HistoryTests.PlayDemo(120);
        Assert.True(rt.SetLoop(30, 60));
        Assert.Equal(PlaybackMode.Loop, rt.Mode);
        Assert.Equal(29, rt.Cursor);
        List<ulong> hashes = new List<ulong>();
        while (rt.Loop!.Iteration <= 10)
        {
            rt.Advance(() => throw new InvalidOperationException("a loop plays the tape"));
            if (rt.Cursor == 60) hashes.Add(rt.Record(60)!.Hash!.Combined);
            Assert.Null(rt.Loop!.IterationDivergence);
        }
        Assert.Equal(10, hashes.Count);
        Assert.Single(hashes.Distinct());
        Assert.DoesNotContain(rt.RuntimeDiagnostics, d => d.Code == Codes.Nondeterminism);
        Assert.Contains("LOOP 30–60 · iteration 11", rt.StatusLine);

        rt.LoopOff();
        Assert.Null(rt.Loop);
        Assert.Equal(PlaybackMode.Paused, rt.Mode);
    }

    [Fact]
    public void ALoopWithNoRangeCoversTheWholeSavedTimeline()
    {
        using RippleRuntime rt = HistoryTests.PlayDemo(120);
        Assert.True(rt.Seek(70));
        Assert.True(rt.SetLoop());
        Assert.Equal((rt.Oldest, 119L), (rt.Loop!.From, rt.Loop.To));
        Assert.Equal(rt.Oldest - 1, rt.Cursor);
        Assert.Equal(PlaybackMode.Loop, rt.Mode);
    }

    [Fact]
    public void AReloadDuringALoopRestartsItWithTheNewCode()
    {
        using DemoCopy demo = new DemoCopy();
        using ProgramHost host = PlayCopy(demo, 100);
        RippleRuntime rt = host.Runtime;
        Assert.True(rt.SetLoop(15, 45));
        while (rt.Loop!.Iteration < 2 || rt.Cursor < 30) rt.Advance(() => InputState.Empty);   // into the second pass

        demo.Edit(Demo.ShipControl, "const float Thrust = 250f;", "const float Thrust = 1000f;");
        Assert.True(host.Reload().Success);
        Assert.Equal(14, rt.Cursor);                                  // back at the loop's start
        Assert.Equal(PlaybackMode.Loop, rt.Mode);
        Assert.Equal(host.Version, rt.CodeVersion);

        // The pass with the new code is compared with the last pass of the old code.
        int iteration = rt.Loop!.Iteration;
        while (rt.Loop!.Iteration == iteration || rt.Cursor < 15) rt.Advance(() => InputState.Empty);
        Divergence difference = rt.Loop!.IterationDivergence!;
        Assert.Equal(20, difference.Frame);
        Assert.Contains("Velocity", difference.Variables);
        Assert.Equal(host.Version, rt.Record(30)!.CodeVersion);
    }

    [Fact]
    public void ALoopSurvivesLongerThanTheHistory()
    {
        using RippleRuntime rt = HistoryTests.PlayDemo(100);
        Assert.True(rt.SetLoop(0, 40));
        for (int i = 0; i < 1300; i++) rt.Advance(() => InputState.Empty);   // over 20 seconds of looping
        Assert.True(rt.Loop!.Iteration > 30);
        Assert.NotNull(rt.Record(0));
        Assert.Null(rt.Loop.IterationDivergence);
        Assert.InRange(rt.Cursor, -1, 40);
    }

    [Fact]
    public void ReRecordingReplacesTheLoopsTapeFromTheClick()
    {
        using RippleRuntime rt = HistoryTests.PlayDemo(120);
        Assert.True(rt.SetLoop(30, 60));
        while (rt.Cursor != 40) rt.Advance(() => InputState.Empty);
        InputState before = rt.Record(35)!.Input;

        rt.TakeOver();                                                  // a click during the loop
        Assert.Contains("recording", rt.StatusLine);
        InputState held = InputState.Next(InputState.Empty, [Key.Right, Key.Space]);
        int reads = 0;
        while (rt.Cursor != 60) rt.Advance(() => { reads++; return InputState.Next(rt.Keys, [Key.Right]); });
        Assert.Equal(20, reads);                                        // frames 41..60 read the keyboard
        Assert.All(Enumerable.Range(41, 20), f => Assert.True(rt.Record(f)!.Input.Down(Key.Right)));
        Assert.Equal(before, rt.Record(35)!.Input);                     // before the click: unchanged
        Assert.True(rt.Record(61)!.Stale);                              // after the loop: the old timeline

        // The next pass replays the new recording without reading the keyboard.
        ulong hash = rt.Record(55)!.Hash!.Combined;
        while (rt.Cursor != 55) rt.Advance(() => throw new InvalidOperationException("the next pass plays the new tape"));
        Assert.Equal(hash, rt.Record(55)!.Hash!.Combined);
        Assert.DoesNotContain(rt.RuntimeDiagnostics, d => d.Code == Codes.Nondeterminism);
        _ = held;
    }

    [Fact]
    public void AHostEditBehindTheHeadMakesTheRestStale()
    {
        using RippleRuntime rt = HistoryTests.PlayDemo(80);
        Assert.True(rt.Seek(20));
        rt.SetGlobal("Score", 500);
        Assert.All(rt.Records().Where(r => r.Frame > 20), r => Assert.True(r.Stale));
        Assert.Equal(59, PlayToEnd(rt));
        Assert.Equal(500, rt.GetGlobal<int>("Score"));
        Assert.Equal(21, rt.Divergence!.Frame);
        Assert.Contains("Score", rt.Divergence.Variables);
        Assert.Contains(rt.Record(21)!.HostEdits, e => e is SetGlobalEdit { Name: "Score" });
    }
}
