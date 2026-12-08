using System.Numerics;
using Ripple.Builtins;
using RL = Raylib_cs.Raylib;
using RlColor = Raylib_cs.Color;
using RlKey = Raylib_cs.KeyboardKey;

namespace Ripple.Runtime;

public sealed record WindowOptions
{
    public string Title { get; init; } = "Ripple";

    /// <summary>Stop after this many frames (null: run until the window closes).</summary>
    public int? Frames { get; init; }

    /// <summary>Scripted input instead of the keyboard.</summary>
    public InputScript? Input { get; init; }

    public int ScreenshotEvery { get; init; }
    public string? ScreenshotDirectory { get; init; }

    /// <summary>Called once per frame before it runs (e.g. to pump editor work).</summary>
    public Action? BeforeFrame { get; init; }
}

/// <summary>
/// Runs a program in a Raylib window: keyboard input, sinks in the draw phase, screenshots, the history status line, and
/// a click to take control from playback (HISTORY_SPEC H3). The window has no other controls; those live in the editor.
/// </summary>
public static class RaylibHost
{
    private static readonly (Key Key, RlKey Raylib)[] KeyMap = BuildKeyMap();

    private static (Key, RlKey)[] BuildKeyMap()
    {
        List<(Key, RlKey)> map = new List<(Key, RlKey)>();
        foreach (Key key in Enum.GetValues<Key>())
        {
            if (key == Key.None) continue;
            if (Enum.TryParse<RlKey>(key.ToString(), out RlKey rl)) map.Add((key, rl));
        }
        return map.ToArray();
    }

    /// <summary>Returns the number of frames run.</summary>
    public static int Run(RippleRuntime runtime, WindowOptions options)
    {
        RL.SetTraceLogLevel(Raylib_cs.TraceLogLevel.Warning);
        RL.InitWindow(runtime.ScreenWidth, runtime.ScreenHeight, options.Title);
        runtime.TextMeasure = (text, size) => RL.MeasureText(text, size);
        RL.SetTargetFPS(60);
        RaylibRenderer renderer = new RaylibRenderer();
        if (options.ScreenshotDirectory is not null) System.IO.Directory.CreateDirectory(options.ScreenshotDirectory);

        int frame = 0;
        // Keys pressed on ticks that run no frame (slow motion) still count as pressed on the next frame that runs.
        HashSet<Key> pressedSince = new HashSet<Key>();
        try
        {
            while (!RL.WindowShouldClose() && (options.Frames is null || frame < options.Frames))
            {
                options.BeforeFrame?.Invoke();
                renderer.ScreenshotPath = null;
                renderer.Overlay = runtime.StatusLine;
                foreach ((Key key, RlKey rl) in KeyMap)
                    if (RL.IsKeyPressed(rl)) pressedSince.Add(key);
                // A click into the window takes control from playback or a loop (H3).
                if (options.Input is null && RL.IsMouseButtonPressed(Raylib_cs.MouseButton.Left) && runtime.Mode != PlaybackMode.Live)
                {
                    runtime.TakeOver();
                    pressedSince.Clear();
                }

                // Called only when a live frame runs: while paused or playing the tape, the keyboard is not read.
                InputState NextInput()
                {
                    InputState input;
                    if (options.Input is not null)
                    {
                        input = options.Input.StateFor(runtime.FrameCount);
                    }
                    else
                    {
                        // Pressed and released are relative to the previous frame's keys in the current timeline.
                        IEnumerable<Key> down = KeyMap.Where(k => RL.IsKeyDown(k.Raylib)).Select(k => k.Key);
                        input = InputState.Next(runtime.Keys, down, pressedSince);
                        pressedSince.Clear();
                    }
                    if (options.ScreenshotEvery > 0 && options.ScreenshotDirectory is not null && frame % options.ScreenshotEvery == 0)
                        renderer.ScreenshotPath = Path.Combine(options.ScreenshotDirectory, $"frame_{frame:D5}.png");
                    return input;
                }

                if (runtime.Advance(NextInput, renderer) is not null) frame++;
                if (runtime.Mode != PlaybackMode.Live) pressedSince.Clear();
            }
        }
        finally
        {
            RL.CloseWindow();
        }
        return frame;
    }

    private sealed class RaylibRenderer : IFrameRenderer
    {
        public string? ScreenshotPath { get; set; }

        /// <summary>The runtime's status line, drawn over the game after the sinks (and after any screenshot).</summary>
        public string? Overlay { get; set; }

        private static RlColor C(Color c) => new(c.R, c.G, c.B, c.A);

        private static string Ascii(string s) =>
            s.Replace("·", "-").Replace("×", "x").Replace("½", "1/2").Replace("¼", "1/4").Replace("⅒", "1/10").Replace("–", "-");

        public void BeginDraw()
        {
            RL.BeginDrawing();
            RL.ClearBackground(RlColor.Black);
        }

        public void EndDraw()
        {
            if (ScreenshotPath is not null)
            {
                // Capture before EndDrawing swaps buffers. TakeScreenshot ignores directories, so export directly.
                Raylib_cs.Rlgl.DrawRenderBatchActive(); // flush batched draws first
                Raylib_cs.Image image = RL.LoadImageFromScreen();
                RL.ExportImage(image, ScreenshotPath);
                RL.UnloadImage(image);
            }
            if (Overlay is not null)
            {
                const int size = 16;
                string text = Ascii(Overlay); // Raylib's default font has ASCII glyphs only
                int width = RL.MeasureText(text, size);
                int x = RL.GetScreenWidth() - width - 14;
                // Top right, one line below the corner, so it does not cover a HUD drawn in the corner itself.
                RL.DrawRectangle(x - 7, 34, width + 14, size + 10, new RlColor(0, 0, 0, 180));
                RL.DrawText(text, x, 39, size, new RlColor(255, 214, 120, 255));
            }
            RL.EndDrawing();
        }

        public void ClearBackground(Color color) => RL.ClearBackground(C(color));
        public void DrawLine(Vector2 start, Vector2 end, Color color) => RL.DrawLineV(start, end, C(color));
        public void DrawCircle(Vector2 center, float radius, Color color) => RL.DrawCircleV(center, radius, C(color));
        public void DrawCircleLines(Vector2 center, float radius, Color color) => RL.DrawCircleLinesV(center, radius, C(color));
        public void DrawTriangleLines(Vector2 a, Vector2 b, Vector2 c, Color color) => RL.DrawTriangleLines(a, b, c, C(color));
        public void DrawRectangleLines(int x, int y, int width, int height, Color color) => RL.DrawRectangleLines(x, y, width, height, C(color));
        public void DrawPolyLines(Vector2 center, int sides, float radius, float rotationDegrees, Color color) => RL.DrawPolyLines(center, sides, radius, rotationDegrees, C(color));
        public void DrawText(string text, int x, int y, int fontSize, Color color) => RL.DrawText(text, x, y, fontSize, C(color));
        public int MeasureText(string text, int fontSize) => RL.MeasureText(text, fontSize);
    }
}
