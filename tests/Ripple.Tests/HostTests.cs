using System.Numerics;
using System.Text.Json;
using Ripple.Builtins;
using Ripple.Cli;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>Records drawing calls instead of rendering them.</summary>
public sealed class RecordingRenderer : IFrameRenderer
{
    public List<string> Calls { get; } = [];
    public bool InDraw { get; private set; }

    public void BeginDraw() { Calls.Add("Begin"); InDraw = true; }
    public void EndDraw() { Calls.Add("End"); InDraw = false; }

    private void Rec(string call)
    {
        Assert.True(InDraw, $"{call} outside the draw phase");
        Calls.Add(call);
    }

    public void ClearBackground(Color color) => Rec("Clear");
    public void DrawLine(Vector2 start, Vector2 end, Color color) => Rec($"Line {start}->{end}");
    public void DrawCircle(Vector2 center, float radius, Color color) => Rec($"Circle {center} {radius}");
    public void DrawCircleLines(Vector2 center, float radius, Color color) => Rec($"CircleLines {center} {radius}");
    public void DrawTriangleLines(Vector2 a, Vector2 b, Vector2 c, Color color) => Rec("Triangle");
    public void DrawRectangleLines(int x, int y, int width, int height, Color color) => Rec("Rect");
    public void DrawPolyLines(Vector2 center, int sides, float radius, float rotationDegrees, Color color) => Rec("Poly");
    public void DrawText(string text, int x, int y, int fontSize, Color color) => Rec($"Text {text}");
    public int MeasureText(string text, int fontSize) => text.Length * fontSize / 2;
}

/// <summary>The world draws Screen after commit; headless runs; the CLI.</summary>
public class HostTests
{
    [Fact]
    public void TheWorldDrawsTheSettledScreenAfterCommit()
    {
        using RippleRuntime rt = Run.Start("int Score = 0;",
            "void On(Written<float> DeltaTime) { Score += 1; }",
            "void On(int Score) { }",
            "DrawList Screen => Circle(Vector2.Zero, Score, Color.Red) + Text($\"Score {Score}\", 10, 10, 20, Color.White);");
        RecordingRenderer renderer = new RecordingRenderer();
        rt.RunFrame(InputState.Empty, renderer);
        renderer.Calls.Clear();
        rt.RunFrame(InputState.Empty, renderer);
        // The screen is defined from settled values: Score is already 2.
        Assert.Equal(["Begin", "Circle <0, 0> 2", "Text Score 2", "End"], renderer.Calls);
    }

    [Fact]
    public void HeadlessRunsStillSettleTheScreen()
    {
        using RippleRuntime rt = Run.Start("int Score = 0;", "DrawList Screen => Text($\"Score {Score}\", 10, 10, 20, Color.White);");
        FrameReport report = rt.RunFrame(InputState.Empty);
        Assert.Empty(report.Ran);                            // a definition, not a reaction
        Assert.Single(rt.Screen.Value);
    }

    [Fact]
    public void PerEntityDrawingDrawsEachEntity()
    {
        using RippleRuntime rt = Run.Start("Component<Vector2> Position;",
            "DrawList Screen(in Vector2 Position) => CircleLines(Position, 3, Color.White);");
        rt.SpawnNow(new Dictionary<string, string> { ["Position"] = """{"X":1,"Y":2}""" });
        rt.SpawnNow(new Dictionary<string, string> { ["Position"] = """{"X":3,"Y":4}""" });
        RecordingRenderer renderer = new RecordingRenderer();
        rt.RunFrame(InputState.Empty, renderer);
        Assert.Equal(["Begin", "CircleLines <1, 2> 3", "CircleLines <3, 4> 3", "End"], renderer.Calls);
    }

    [Fact]
    public async Task CliHeadlessRunWithInputScriptDumpsState()
    {
        string dir = Directory.CreateTempSubdirectory("ripple-cli-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "Presses.cs"), "int Presses = 0;");
            File.WriteAllText(Path.Combine(dir, "on KeySpace.cs"), "void On(bool KeySpace)\n{\n    if (KeySpace) Presses++;\n}\n");
            File.WriteAllText(Path.Combine(dir, "Screen.cs"), "DrawList Screen => Text(Presses.ToString(), 1, 1, 10, Color.White);\n");
            string script = Path.Combine(dir, "..", Path.GetFileName(dir) + "-input.json");
            File.WriteAllText(script, """[ {"frame": 3, "pressed": ["Space"]}, {"frame": 7, "pressed": ["Space"]}, {"frame": 50, "pressed": ["Space"]} ]""");
            string dump = Path.Combine(Path.GetTempPath(), Path.GetFileName(dir) + "-state.json");

            StringWriter output = new StringWriter();
            int exit = await CliApp.RunAsync(["run", dir, "--headless", "--frames", "20", "--input", script, "--dump-state", dump], output, output);
            Assert.True(exit == 0, output.ToString());
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(dump));
            Assert.Equal(2, doc.RootElement.GetProperty("globals").GetProperty("Presses").GetInt32());
            Assert.Equal(20, doc.RootElement.GetProperty("frame").GetInt32());
            File.Delete(script);
            File.Delete(dump);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task CliCheckAndGraph()
    {
        string dir = Directory.CreateTempSubdirectory("ripple-cli-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "Score.cs"), "int Score = 0;");
            File.WriteAllText(Path.Combine(dir, "on Written DeltaTime.cs"), "void On(Written<float> DeltaTime) { Score += (int)Time; }");
            StringWriter output = new StringWriter();
            Assert.Equal(0, await CliApp.RunAsync(["check", dir], output, output));
            Assert.Contains("0 error(s)", output.ToString());

            output = new StringWriter();
            Assert.Equal(0, await CliApp.RunAsync(["graph", dir, "--json"], output, output));
            using JsonDocument doc = JsonDocument.Parse(output.ToString());
            Assert.Equal(4, doc.RootElement.GetProperty("nodes").GetArrayLength()); // Score, Time, DeltaTime, the reaction

            File.WriteAllText(Path.Combine(dir, "on KeyB.cs"), "void On(bool KeyB) { Nope(); }");
            output = new StringWriter();
            Assert.Equal(1, await CliApp.RunAsync(["check", dir], output, output));
            Assert.Contains("on KeyB.cs(1,22): error RP005", output.ToString());
        }
        finally { Directory.Delete(dir, true); }
    }
}
