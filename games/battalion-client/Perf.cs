using System.Diagnostics;

namespace Battalion;

/// <summary>
/// Where the client's frame time goes, for the harness log: the longest gap between frames, how many frames took over 25 ms,
/// and the longest time spent polling the server, in _Process and in _PhysicsProcess (the logic program), since the last read.
/// </summary>
public static class Perf
{
    public static double Poll, Process, Physics, Gap;
    public static int Frames, Hitches, SlideBack, SlideSnap, SlideStall;
    private static long _last;
    private static float _slide;
    private static int _tables;

    /// <summary>How far the AI bodies are through their slide this frame: counts slides that went back, tick changes that snapped
    /// bodies on from short of the end, and frames held at the end waiting for the next tick.</summary>
    public static void Slide(float slide, int tables)
    {
        if (tables == _tables && slide < _slide - 0.02f) SlideBack++;
        if (tables != _tables && _slide < 0.85f) SlideSnap++;
        if (slide >= 1.3f || (slide >= 1 && slide == _slide)) SlideStall++;
        _slide = slide;
        _tables = tables;
    }

    public static float GapMin = 99, GapMax;
    public static string Gaps = "";

    /// <summary>The time between two server ticks, as they came.</summary>
    public static void Tick(float gap)
    {
        if (gap < GapMin) GapMin = gap;
        if (gap > GapMax) GapMax = gap;
        if (Gaps.Length < 200) Gaps += $" {gap * 1000:0}";
    }

    public static void Frame()
    {
        long now = Stopwatch.GetTimestamp();
        if (_last != 0)
        {
            double ms = (now - _last) * 1000.0 / Stopwatch.Frequency;
            if (ms > Gap) Gap = ms;
            if (ms > 25) Hitches++;
        }
        _last = now;
        Frames++;
    }

    public static void Add(ref double worst, long since)
    {
        double ms = (Stopwatch.GetTimestamp() - since) * 1000.0 / Stopwatch.Frequency;
        if (ms > worst) worst = ms;
    }

    /// <summary>The numbers since the last read, as one line; then starts over.</summary>
    public static string Read(double seconds)
    {
        string s = $"fps {Frames / seconds:0} worst gap {Gap:0} ms hitches {Hitches} slide back {SlideBack} snap {SlideSnap} stall {SlideStall} worst poll {Poll:0.0} process {Process:0.0} physics {Physics:0.0} ms";
        s += $" ticks{Gaps}";
        Gaps = "";
        Poll = Process = Physics = Gap = 0;
        Frames = Hitches = SlideBack = SlideSnap = SlideStall = 0;
        return s;
    }
}
