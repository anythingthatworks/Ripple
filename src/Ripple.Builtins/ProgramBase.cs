using System.Numerics;
using System.Runtime.CompilerServices;

namespace Ripple.Builtins;

/// <summary>Services the runtime provides to a running program (built-in variables, entities, drawing).</summary>
public interface IRuntimeServices
{
    float Time { get; }
    float DeltaTime { get; }
    long FrameCount { get; }
    int ScreenWidth { get; }
    int ScreenHeight { get; }
    InputState Keys { get; }
    long RunSeed { get; }

    Entity Spawn();
    void Destroy(Entity e);

    /// <summary>The active drawing surface, or null outside the draw phase.</summary>
    IDrawing? Drawing { get; }
}

/// <summary>Drawing primitives. The Raylib host implements this; headless runs have none.</summary>
public interface IDrawing
{
    void ClearBackground(Color color);
    void DrawLine(Vector2 start, Vector2 end, Color color);
    void DrawCircle(Vector2 center, float radius, Color color);
    void DrawCircleLines(Vector2 center, float radius, Color color);
    void DrawTriangleLines(Vector2 a, Vector2 b, Vector2 c, Color color);
    void DrawRectangleLines(int x, int y, int width, int height, Color color);
    void DrawPolyLines(Vector2 center, int sides, float radius, float rotationDegrees, Color color);
    void DrawText(string text, int x, int y, int fontSize, Color color);
    int MeasureText(string text, int fontSize);
}

/// <summary>
/// Where a compiled program's state lives. Implemented by the host so that state survives hot reload.
/// Called only from generated code.
/// </summary>
public interface IProgramState
{
    StrongBox<T> Global<T>(string name, string typeName, Func<T> initialValue);
    ComponentTable Table(string name, Type valueType, string typeName);
    EventQueue Events(string name, Type valueType, string typeName);
    object? PreviousGlobal(string name);
    ComponentTable PreviousTable(string name);
    EventQueue PreviousEvents(string name);

    /// <summary>Live entities that have every one of the given components, in id order.</summary>
    IReadOnlyList<Entity> Query(params ComponentTable[] tables);
}

/// <summary>
/// Base class of the synthetic <c>RippleProgram</c> class that all fragments are compiled into.
/// Its protected members are the language built-ins (section 4.8 of the spec).
/// </summary>
public abstract class ProgramBase
{
    private IRuntimeServices? _rt;

    /// <summary>Set by the host before any listener runs.</summary>
    public IRuntimeServices __Runtime
    {
        get => _rt ?? throw new InvalidOperationException("Program is not attached to a runtime.");
        set => _rt = value;
    }

    // ---- Built-in variables (written only by the runtime) ----
    /// <summary>Seconds since the program started (fixed 1/60 s per frame, so runs are reproducible).</summary>
    protected float Time => __Runtime.Time;
    /// <summary>Seconds per frame: the time step to integrate with.</summary>
    protected float DeltaTime => __Runtime.DeltaTime;
    /// <summary>The number of the frame being run, starting at 0.</summary>
    protected long FrameCount => __Runtime.FrameCount;
    /// <summary>Width of the window in pixels.</summary>
    protected int ScreenWidth => __Runtime.ScreenWidth;
    /// <summary>Height of the window in pixels.</summary>
    protected int ScreenHeight => __Runtime.ScreenHeight;
    /// <summary>The keyboard this frame: <c>Keys.Down(Key.Up)</c> while held, <c>Keys.Pressed(Key.Space)</c> on the frame it goes down.</summary>
    protected InputState Keys => __Runtime.Keys;

    // ---- Entities (write the built-in Entities variable) ----
    /// <summary>Creates an entity. It joins the tables you assign components to, and per-entity listeners see it from the next frame.</summary>
    /// <returns>The new entity, to set its components with, e.g. <c>Position[e] = ...</c>.</returns>
    protected Entity Spawn() => __Runtime.Spawn();
    /// <summary>Removes an entity and all its components at the end of the frame.</summary>
    /// <param name="e">The entity to remove. Destroying one twice is harmless.</param>
    protected void Destroy(Entity e) => __Runtime.Destroy(e);

    /// <summary>The run's only source of real entropy: random for each windowed run, 0 headless, set with --run-seed. It never changes during a run.</summary>
    protected long RunSeed => __Runtime.RunSeed;

    // ---- Chaos: pure, keyed pseudo-randomness (allowed in helpers) ----
    /// <summary>
    /// A pseudo-random number in [0, 1) computed from its keys: the same keys always give the same number, so an edit
    /// changes only the values whose keys it changes. Key on the game's own logic (loop indices, wave numbers, event
    /// payload fields, positions, the frame a round started), never on entity ids, which shift when anything spawns.
    /// Use FrameCount only for a value that should differ every frame, and RunSeed for one that differs between runs.
    /// </summary>
    /// <param name="a">A key: int, long, float, double, bool, enum, Vector2, Entity or string.</param>
    /// <param name="b">Another key (optional). Keys are combined in order.</param>
    /// <param name="c">Another key (optional).</param>
    /// <param name="d">Another key (optional).</param>
    protected float Chaos(ChaosKey a, ChaosKey b = default, ChaosKey c = default, ChaosKey d = default) => ChaosHash.Unit(a, b, c, d);
    /// <summary>A pseudo-random number in [min, max) computed from its keys, like <c>Chaos</c>.</summary>
    /// <param name="min">The smallest value it can return.</param>
    /// <param name="max">The value it stays below.</param>
    /// <param name="a">A key from the game's logic (a loop index, a wave number, a position); never an entity id.</param>
    /// <param name="b">Another key (optional).</param>
    /// <param name="c">Another key (optional).</param>
    /// <param name="d">Another key (optional).</param>
    protected float ChaosRange(float min, float max, ChaosKey a, ChaosKey b = default, ChaosKey c = default, ChaosKey d = default) =>
        min + (max - min) * ChaosHash.Unit(a, b, c, d);
    /// <summary>A pseudo-random unit vector computed from its keys, like <c>Chaos</c>.</summary>
    /// <param name="a">A key from the game's logic (a loop index, a wave number, a position); never an entity id.</param>
    /// <param name="b">Another key (optional).</param>
    /// <param name="c">Another key (optional).</param>
    /// <param name="d">Another key (optional).</param>
    protected Vector2 ChaosDirection(ChaosKey a, ChaosKey b = default, ChaosKey c = default, ChaosKey d = default)
    {
        var angle = ChaosHash.Unit(a, b, c, d) * MathF.Tau;
        return new Vector2(MathF.Cos(angle), MathF.Sin(angle));
    }

    // ---- Removed randomness: declared so the analyzer can explain RP023 instead of reporting an unknown name ----
    /// <summary>Not available: use <c>Chaos(keys)</c>. One shared random stream makes every edit shift every random value after it (RP023).</summary>
    [Obsolete("Use Chaos(keys) (RP023).")]
    protected float RandomFloat() => throw new InvalidOperationException("RandomFloat was replaced by Chaos (RP023).");
    /// <summary>Not available: use <c>ChaosRange(min, max, keys)</c> (RP023).</summary>
    [Obsolete("Use ChaosRange(min, max, keys) (RP023).")]
    protected float RandomRange(float min, float max) => throw new InvalidOperationException("RandomRange was replaced by ChaosRange (RP023).");

    /// <summary>The value of a variable at the end of the previous frame. Reading it creates no ordering edge, so it breaks cycles.</summary>
    /// <param name="variable">A program variable (global, component or event), passed directly.</param>
    protected T Previous<T>(T variable) =>
        throw new InvalidOperationException("Previous(...) must be applied directly to a variable; the compiler rewrites it.");

    // ---- Drawing (only legal in sinks) ----
    private IDrawing Draw => __Runtime.Drawing ?? throw new InvalidOperationException("Drawing is only available in sinks during the draw phase.");
    /// <summary>Fills the window with a color. Sinks only.</summary>
    protected void ClearBackground(Color color) => Draw.ClearBackground(color);
    /// <summary>Draws a line. Sinks only.</summary>
    /// <param name="start">One end, in pixels.</param>
    /// <param name="end">The other end, in pixels.</param>
    /// <param name="color">Line color.</param>
    protected void DrawLine(Vector2 start, Vector2 end, Color color) => Draw.DrawLine(start, end, color);
    /// <summary>Draws a filled circle. Sinks only.</summary>
    /// <param name="center">Center, in pixels.</param>
    /// <param name="radius">Radius, in pixels.</param>
    /// <param name="color">Fill color.</param>
    protected void DrawCircle(Vector2 center, float radius, Color color) => Draw.DrawCircle(center, radius, color);
    /// <summary>Draws a circle outline. Sinks only.</summary>
    /// <param name="center">Center, in pixels.</param>
    /// <param name="radius">Radius, in pixels.</param>
    /// <param name="color">Outline color.</param>
    protected void DrawCircleLines(Vector2 center, float radius, Color color) => Draw.DrawCircleLines(center, radius, color);
    /// <summary>Draws a triangle outline through three corners. Sinks only.</summary>
    protected void DrawTriangleLines(Vector2 a, Vector2 b, Vector2 c, Color color) => Draw.DrawTriangleLines(a, b, c, color);
    /// <summary>Draws a rectangle outline from its top-left corner. Sinks only.</summary>
    protected void DrawRectangleLines(int x, int y, int width, int height, Color color) => Draw.DrawRectangleLines(x, y, width, height, color);
    /// <summary>Draws a regular polygon outline. Sinks only.</summary>
    protected void DrawPolyLines(Vector2 center, int sides, float radius, float rotationDegrees, Color color) => Draw.DrawPolyLines(center, sides, radius, rotationDegrees, color);
    /// <summary>Draws text with its top-left corner at (x, y). Sinks only.</summary>
    /// <param name="text">The text.</param>
    /// <param name="x">Left edge, in pixels.</param>
    /// <param name="y">Top edge, in pixels.</param>
    /// <param name="fontSize">Height of the text, in pixels.</param>
    /// <param name="color">Text color.</param>
    protected void DrawText(string text, int x, int y, int fontSize, Color color) => Draw.DrawText(text, x, y, fontSize, color);
    /// <summary>The width text would have when drawn at a font size, in pixels. Sinks only.</summary>
    protected int MeasureText(string text, int fontSize) => Draw.MeasureText(text, fontSize);

    // ---- Generated by the compiler ----
    /// <summary>Entities processed by the most recent per-entity dispatcher run (for frame traces).</summary>
    public int __EntitiesProcessed;

    public virtual void __Bind(IProgramState state) { }
    public virtual Action? __GetListener(string name) => null;
}

/// <summary>Names of built-in members, shared by the analyzer and compiler.</summary>
public static class BuiltinNames
{
    public static readonly IReadOnlyDictionary<string, string> Variables = new Dictionary<string, string>
    {
        ["Time"] = "float",
        ["DeltaTime"] = "float",
        ["FrameCount"] = "long",
        ["ScreenWidth"] = "int",
        ["ScreenHeight"] = "int",
        ["Keys"] = "InputState",
        ["Entities"] = "Entity set",
        ["RunSeed"] = "long",
    };

    /// <summary>Built-in variables that are considered changed every frame.</summary>
    public static readonly IReadOnlySet<string> ChangeEveryFrame = new HashSet<string> { "Time", "DeltaTime", "FrameCount" };

    public const string Entities = "Entities";

    public static readonly IReadOnlySet<string> EntityFunctions = new HashSet<string> { "Spawn", "Destroy" };

    /// <summary>The removed seeded-random built-ins: calling them is RP023. They stay reserved names.</summary>
    public static readonly IReadOnlySet<string> RandomFunctions = new HashSet<string> { "RandomFloat", "RandomRange" };

    public static readonly IReadOnlySet<string> ChaosFunctions = new HashSet<string> { "Chaos", "ChaosRange", "ChaosDirection" };

    public static readonly IReadOnlySet<string> DrawingFunctions = new HashSet<string>
    {
        "ClearBackground", "DrawLine", "DrawCircle", "DrawCircleLines", "DrawTriangleLines",
        "DrawRectangleLines", "DrawPolyLines", "DrawText", "MeasureText",
    };

    public const string Previous = "Previous";

    public static bool IsReserved(string name) =>
        Variables.ContainsKey(name) || EntityFunctions.Contains(name) || RandomFunctions.Contains(name) || ChaosFunctions.Contains(name) ||
        DrawingFunctions.Contains(name) || name == Previous || name == "ChaosKey" || name == "RippleProgram" || name.StartsWith("__");
}
