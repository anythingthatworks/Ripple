using Ripple.Builtins;
using Ripple.Core;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>H3: playback, the time scale and take-over.</summary>
public class PlaybackTests
{
    private static Func<InputState> Scripted(RippleRuntime rt, InputScript script) => () => script.StateFor(rt.FrameCount);

    [Fact]
    public void TheStateAfterNFramesIsTheSameAtEverySpeed()
    {
        string RunAt(float speed, out int ticks)
        {
            using RippleRuntime rt = Demo.Start(2);
            Assert.True(rt.SetSpeed(speed));
            InputScript script = InputScript.Parse(HistoryTests.Script);
            Func<InputState> input = Scripted(rt, script);
            ticks = 0;
            int frames = 0;
            while (frames < 160)
            {
                ticks++;
                if (rt.Advance(input) is not null) frames = (int)rt.FrameCount;
            }
            return StateJson.Dump(rt);
        }

        string full = RunAt(1f, out int fullTicks);
        string quarter = RunAt(0.25f, out int quarterTicks);
        Assert.Equal(full, quarter);
        Assert.Equal(160, fullTicks);                       // one frame per tick at 1×
        Assert.Equal(640, quarterTicks);                    // one frame every 4 ticks at ¼×
        string fast = RunAt(4f, out int fastTicks);
        Assert.Equal(full, fast);
        Assert.Equal(40, fastTicks);                        // four frames a tick at 4×
        Assert.Equal(StateJson.Dump(Demo.Start(2).Also(rt => { InputScript s = InputScript.Parse(HistoryTests.Script); while (rt.FrameCount < 160) rt.RunFrame(s.StateFor(rt.FrameCount)); })), full);
        Assert.False(Demo.Start(2).SetSpeed(0.3f));
    }

    [Fact]
    public void PlaybackFromKReproducesEveryRecordedHash()
    {
        using RippleRuntime rt = HistoryTests.PlayDemo(200);
        Dictionary<long, ulong> recorded = rt.Records().ToDictionary(r => r.Frame, r => r.Hash!.Combined);
        string head = StateJson.Dump(rt);
        Assert.True(rt.Seek(40));
        rt.Resume();
        Assert.Equal(PlaybackMode.Playback, rt.Mode);
        int played = 0;
        while (rt.Mode == PlaybackMode.Playback)
        {
            if (rt.Advance(() => throw new InvalidOperationException("playback reads the tape, not the keyboard")) is not null) played++;
        }
        Assert.Equal(159, played);                          // frames 41..199
        Assert.Equal(PlaybackMode.Paused, rt.Mode);         // the end of the tape pauses
        Assert.True(rt.EndOfRecording);
        Assert.Contains("End of recording", rt.StatusLine);
        Assert.Equal(199, rt.Cursor);
        foreach (FrameRecord r in rt.Records()) Assert.Equal(recorded[r.Frame], r.Hash!.Combined);
        Assert.DoesNotContain(rt.RuntimeDiagnostics, d => d.Code == Codes.Nondeterminism);
        Assert.Equal(head, StateJson.Dump(rt));

        rt.Resume();                                        // from the end of the tape, play goes live
        Assert.Equal(PlaybackMode.Live, rt.Mode);
        Assert.NotNull(rt.Advance(() => InputState.Empty));
        Assert.Equal(200, rt.Head);
    }

    [Fact]
    public void TakingOverCutsTheTapeAndRecordsNewInput()
    {
        using RippleRuntime rt = HistoryTests.PlayDemo(120);
        Assert.True(rt.Seek(60));
        rt.Resume();
        for (int i = 0; i < 10; i++) rt.Advance(() => InputState.Empty);
        Assert.Equal(70, rt.Cursor);
        Assert.Contains("click to take control", rt.StatusLine);

        rt.TakeOver();                                      // a click into the game window
        Assert.Equal(PlaybackMode.Live, rt.Mode);
        Assert.Equal(70, rt.Head);                          // everything after the cursor was dropped
        Assert.Null(rt.Record(71));
        Assert.Equal(70, rt.History().Cut);
        Assert.Null(rt.StatusLine);                         // live at 1× shows nothing

        InputState fire = InputState.Next(rt.Keys, [Key.Space]);
        rt.Advance(() => fire);
        Assert.Equal(71, rt.Head);
        Assert.Equal(fire, rt.Record(71)!.Input);           // the new input is on the tape
    }

    [Fact]
    public void RunningALiveFrameBehindTheHeadAlsoCutsTheTape()
    {
        using RippleRuntime rt = Run.Start("int N = 0;", "void On(Written<float> DeltaTime) { N = (int)FrameCount; }");
        rt.Frames(30);
        Assert.True(rt.Seek(10));
        rt.Frame();
        Assert.Equal(11, rt.Head);
        Assert.Equal(11, rt.GetGlobal<int>("N"));
        Assert.Equal(12, rt.Records().Count);
    }

    [Fact]
    public void StatusLinesDescribeTheMode()
    {
        using RippleRuntime rt = Run.Start("int N = 0;", "void On(Written<float> DeltaTime) { N = (int)FrameCount; }");
        rt.Frames(10);
        Assert.Null(rt.StatusLine);
        rt.SetSpeed(0.5f);
        Assert.Equal("LIVE ½×", rt.StatusLine);
        rt.Pause();
        Assert.Equal("PAUSED · frame 9", rt.StatusLine);
        rt.Seek(4);
        rt.SetSpeed(0.25f);
        rt.Resume();
        Assert.Equal("PLAYBACK ¼× · click to take control", rt.StatusLine);
        rt.SetLoop(2, 6);
        Assert.StartsWith("LOOP 2–6 · iteration 1", rt.StatusLine);
    }
}

internal static class TestExtensions
{
    /// <summary>Runs an action on a value and returns it, for one-line setups.</summary>
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}
