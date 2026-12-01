using System.Numerics;

namespace Ripple.Builtins;

/// <summary>Services the runtime (the world) provides to a running program: its input variables, its output, entities.</summary>
public interface IRuntimeServices
{
    float Time { get; }
    float DeltaTime { get; }
    long FrameCount { get; }
    int ScreenWidth { get; }
    int ScreenHeight { get; }
    long RunSeed { get; }
    bool Started { get; }
    bool KeyDown(Key key);

    /// <summary>Connected network clients (empty without a network host).</summary>
    System.Collections.Immutable.ImmutableArray<ClientInput> Clients { get; }

    /// <summary>The world output the program draws to (TRIGGERS_SPEC 4).</summary>
    GlobalVar<DrawList> Screen { get; }

    Entity Spawn();
    void Destroy(Entity e);

    /// <summary>The width text would have when drawn, in pixels (the window's font when there is one).</summary>
    int MeasureText(string text, int fontSize);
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
    GlobalVar<T> Global<T>(string name, string typeName, Func<T> initialValue);
    ComponentTable Table(string name, Type valueType, string typeName);

    /// <summary>Live entities that have every one of the given components, in id order.</summary>
    IReadOnlyList<Entity> Query(params ComponentTable[] tables);
}

/// <summary>
/// One run of a function (TRIGGERS_SPEC 5.2): what triggered it. For each trigger parameter, in declaration order,
/// <see cref="Old"/> and <see cref="New"/> hold the values the parameter carries; <see cref="Entity"/> is the triggering
/// entity for component triggers.
/// </summary>
public sealed class Invocation(object?[] old, object?[] @new, int? entity)
{
    public object?[] Old { get; } = old;
    public object?[] New { get; } = @new;
    public int? Entity { get; } = entity;

    /// <summary>A trigger value as its parameter type (a missing value, such as the old value of a first write, is the default).</summary>
    public static T As<T>(object? value) => value is T t ? t : default!;
}

/// <summary>
/// Base class of the synthetic <c>RippleProgram</c> class that all fragments are compiled into.
/// Its protected members are the language built-ins.
/// </summary>
public abstract class ProgramBase
{
    private IRuntimeServices? _rt;

    /// <summary>Set by the host before any function runs.</summary>
    public IRuntimeServices __Runtime
    {
        get => _rt ?? throw new InvalidOperationException("Program is not attached to a runtime.");
        set => _rt = value;
    }

    // ---- World inputs: the world writes them at the start of every instant; programs read and trigger on them ----
    /// <summary>Seconds since the program started (a fixed 1/60 s per instant, so runs are reproducible). Written every instant, and changes every instant.</summary>
    protected float Time => __Runtime.Time;
    /// <summary>Seconds per instant: the time step to integrate with. Written every instant, so <c>Written&lt;float&gt; DeltaTime</c> runs a function every frame.</summary>
    protected float DeltaTime => __Runtime.DeltaTime;
    /// <summary>The number of the instant, starting at 0. Written every instant, and changes every instant.</summary>
    protected long FrameCount => __Runtime.FrameCount;
    /// <summary>Width of the window in pixels.</summary>
    protected int ScreenWidth => __Runtime.ScreenWidth;
    /// <summary>Height of the window in pixels.</summary>
    protected int ScreenHeight => __Runtime.ScreenHeight;
    /// <summary>The run's only source of real entropy: random for each windowed run, 0 headless, set with --run-seed. It never changes during a run.</summary>
    protected long RunSeed => __Runtime.RunSeed;
    /// <summary>False before the first instant; the world sets it to true in the first instant (it changes once), for setup with nothing else to trigger on.</summary>
    protected bool Started => __Runtime.Started;
    /// <summary>The connected network clients, one entry per connection, sorted by id. A network host writes it every instant; it changes when any client moves, acts, joins or leaves. Empty without a network host.</summary>
    protected System.Collections.Immutable.ImmutableArray<ClientInput> Clients => __Runtime.Clients;
    /// <summary>True while the Left key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyLeft => __Runtime.KeyDown(Key.Left);
    /// <summary>True while the Right key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyRight => __Runtime.KeyDown(Key.Right);
    /// <summary>True while the Up key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyUp => __Runtime.KeyDown(Key.Up);
    /// <summary>True while the Down key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyDown => __Runtime.KeyDown(Key.Down);
    /// <summary>True while the Space key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeySpace => __Runtime.KeyDown(Key.Space);
    /// <summary>True while the Enter key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyEnter => __Runtime.KeyDown(Key.Enter);
    /// <summary>True while the Escape key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyEscape => __Runtime.KeyDown(Key.Escape);
    /// <summary>True while the Tab key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyTab => __Runtime.KeyDown(Key.Tab);
    /// <summary>True while the Backspace key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyBackspace => __Runtime.KeyDown(Key.Backspace);
    /// <summary>True while the LeftShift key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyLeftShift => __Runtime.KeyDown(Key.LeftShift);
    /// <summary>True while the RightShift key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyRightShift => __Runtime.KeyDown(Key.RightShift);
    /// <summary>True while the LeftControl key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyLeftControl => __Runtime.KeyDown(Key.LeftControl);
    /// <summary>True while the RightControl key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyRightControl => __Runtime.KeyDown(Key.RightControl);
    /// <summary>True while the A key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyA => __Runtime.KeyDown(Key.A);
    /// <summary>True while the B key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyB => __Runtime.KeyDown(Key.B);
    /// <summary>True while the C key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyC => __Runtime.KeyDown(Key.C);
    /// <summary>True while the D key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyD => __Runtime.KeyDown(Key.D);
    /// <summary>True while the E key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyE => __Runtime.KeyDown(Key.E);
    /// <summary>True while the F key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyF => __Runtime.KeyDown(Key.F);
    /// <summary>True while the G key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyG => __Runtime.KeyDown(Key.G);
    /// <summary>True while the H key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyH => __Runtime.KeyDown(Key.H);
    /// <summary>True while the I key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyI => __Runtime.KeyDown(Key.I);
    /// <summary>True while the J key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyJ => __Runtime.KeyDown(Key.J);
    /// <summary>True while the K key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyK => __Runtime.KeyDown(Key.K);
    /// <summary>True while the L key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyL => __Runtime.KeyDown(Key.L);
    /// <summary>True while the M key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyM => __Runtime.KeyDown(Key.M);
    /// <summary>True while the N key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyN => __Runtime.KeyDown(Key.N);
    /// <summary>True while the O key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyO => __Runtime.KeyDown(Key.O);
    /// <summary>True while the P key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyP => __Runtime.KeyDown(Key.P);
    /// <summary>True while the Q key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyQ => __Runtime.KeyDown(Key.Q);
    /// <summary>True while the R key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyR => __Runtime.KeyDown(Key.R);
    /// <summary>True while the S key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyS => __Runtime.KeyDown(Key.S);
    /// <summary>True while the T key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyT => __Runtime.KeyDown(Key.T);
    /// <summary>True while the U key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyU => __Runtime.KeyDown(Key.U);
    /// <summary>True while the V key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyV => __Runtime.KeyDown(Key.V);
    /// <summary>True while the W key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyW => __Runtime.KeyDown(Key.W);
    /// <summary>True while the X key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyX => __Runtime.KeyDown(Key.X);
    /// <summary>True while the Y key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyY => __Runtime.KeyDown(Key.Y);
    /// <summary>True while the Z key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyZ => __Runtime.KeyDown(Key.Z);
    /// <summary>True while the Zero key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyZero => __Runtime.KeyDown(Key.Zero);
    /// <summary>True while the One key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyOne => __Runtime.KeyDown(Key.One);
    /// <summary>True while the Two key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyTwo => __Runtime.KeyDown(Key.Two);
    /// <summary>True while the Three key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyThree => __Runtime.KeyDown(Key.Three);
    /// <summary>True while the Four key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyFour => __Runtime.KeyDown(Key.Four);
    /// <summary>True while the Five key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyFive => __Runtime.KeyDown(Key.Five);
    /// <summary>True while the Six key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeySix => __Runtime.KeyDown(Key.Six);
    /// <summary>True while the Seven key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeySeven => __Runtime.KeyDown(Key.Seven);
    /// <summary>True while the Eight key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyEight => __Runtime.KeyDown(Key.Eight);
    /// <summary>True while the Nine key is held. The world writes it every instant; it changes when the key goes down or up.</summary>
    protected bool KeyNine => __Runtime.KeyDown(Key.Nine);


    // ---- World output ----
    /// <summary>
    /// What the window shows: a definition in parts (REACTIONS_SPEC 7). Each part is a definition of <c>Screen</c>, e.g.
    /// <c>DrawList Screen => Text(...)</c>, or one per entity, <c>DrawList Screen(in Vector2 Position) => Circle(...)</c>;
    /// the world draws their sum after every instant.
    /// </summary>
    protected DrawList Screen => __Runtime.Screen.Value;

    // ---- Entities ----
    /// <summary>Creates an entity. Writes to its components initialize it; it exists, and those writes trigger functions, from the next instant.</summary>
    /// <returns>The new entity, to set its components with, e.g. <c>Position[e] = ...</c>.</returns>
    protected Entity Spawn() => __Runtime.Spawn();
    /// <summary>Removes an entity and all its components at the end of the instant. It triggers nothing.</summary>
    /// <param name="e">The entity to remove. Destroying one twice is harmless.</param>
    protected void Destroy(Entity e) => __Runtime.Destroy(e);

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

    // ---- Drawing: pure helpers that return draw commands, to add to Screen ----
    /// <summary>Fills the window with a color.</summary>
    protected DrawCommand Clear(Color color) => new ClearCommand(color);
    /// <summary>A line.</summary>
    /// <param name="start">One end, in pixels.</param>
    /// <param name="end">The other end, in pixels.</param>
    /// <param name="color">Line color.</param>
    protected DrawCommand Line(Vector2 start, Vector2 end, Color color) => new LineCommand(start, end, color);
    /// <summary>A filled circle.</summary>
    /// <param name="center">Center, in pixels.</param>
    /// <param name="radius">Radius, in pixels.</param>
    /// <param name="color">Fill color.</param>
    protected DrawCommand Circle(Vector2 center, float radius, Color color) => new CircleCommand(center, radius, color);
    /// <summary>A circle outline.</summary>
    /// <param name="center">Center, in pixels.</param>
    /// <param name="radius">Radius, in pixels.</param>
    /// <param name="color">Outline color.</param>
    protected DrawCommand CircleLines(Vector2 center, float radius, Color color) => new CircleLinesCommand(center, radius, color);
    /// <summary>A triangle outline through three corners.</summary>
    protected DrawCommand TriangleLines(Vector2 a, Vector2 b, Vector2 c, Color color) => new TriangleLinesCommand(a, b, c, color);
    /// <summary>A rectangle outline from its top-left corner.</summary>
    protected DrawCommand RectangleLines(int x, int y, int width, int height, Color color) => new RectangleLinesCommand(x, y, width, height, color);
    /// <summary>A regular polygon outline.</summary>
    protected DrawCommand PolyLines(Vector2 center, int sides, float radius, float rotationDegrees, Color color) => new PolyLinesCommand(center, sides, radius, rotationDegrees, color);
    /// <summary>Text with its top-left corner at (x, y).</summary>
    /// <param name="text">The text.</param>
    /// <param name="x">Left edge, in pixels.</param>
    /// <param name="y">Top edge, in pixels.</param>
    /// <param name="fontSize">Height of the text, in pixels.</param>
    /// <param name="color">Text color.</param>
    protected DrawCommand Text(string text, int x, int y, int fontSize, Color color) => new TextCommand(text, x, y, fontSize, color);
    /// <summary>The width text would have when drawn at a font size, in pixels.</summary>
    protected int MeasureText(string text, int fontSize) => __Runtime.MeasureText(text, fontSize);

    // ---- Removed: declared so the analyzer can explain instead of reporting an unknown name ----
    /// <summary>Not available: use <c>Chaos(keys)</c>. One shared random stream makes every edit shift every random value after it (RP023).</summary>
    [Obsolete("Use Chaos(keys) (RP023).")]
    protected float RandomFloat() => throw new InvalidOperationException("RandomFloat was replaced by Chaos (RP023).");
    /// <summary>Not available: use <c>ChaosRange(min, max, keys)</c> (RP023).</summary>
    [Obsolete("Use ChaosRange(min, max, keys) (RP023).")]
    protected float RandomRange(float min, float max) => throw new InvalidOperationException("RandomRange was replaced by ChaosRange (RP023).");

    /// <summary>No longer needed: every read already sees the value at the start of the instant (RP031). It returns its argument.</summary>
    /// <param name="variable">A program variable.</param>
    [Obsolete("Reads already see the start of the instant (RP031).")]
    protected T Previous<T>(T variable) => variable;

    /// <summary>Removed: read or trigger on a key variable instead, e.g. <c>KeySpace</c> (RP033).</summary>
    [Obsolete("Use the key variables, e.g. KeySpace (RP033).")]
    protected InputState Keys => throw new InvalidOperationException("Keys was replaced by the key variables, e.g. KeySpace (RP033).");

    // ---- Generated by the compiler ----
    /// <summary>Entities processed by the most recent per-entity run (for traces).</summary>
    public int __EntitiesProcessed;

    public virtual void __Bind(IProgramState state) { }

    /// <summary>The generated runner of a reaction: it unpacks an invocation into the reaction's parameters.</summary>
    public virtual Action<Invocation>? __GetFunction(string name) => null;

    /// <summary>The generated evaluator of a global definition (the sum of its parts, for an additive one).</summary>
    public virtual Func<object?>? __GetDefinition(string name) => null;

    /// <summary>The generated evaluator of a per-entity definition for one entity.</summary>
    public virtual Func<Entity, object?>? __GetPerEntityDefinition(string name) => null;

    /// <summary>The entities a per-entity definition applies to: those with every one of its <c>in</c> components.</summary>
    public virtual Func<IReadOnlyList<Entity>>? __GetDefinitionDomain(string name) => null;
}

/// <summary>Names of built-in members, shared by the analyzer and compiler.</summary>
public static class BuiltinNames
{
    /// <summary>The world's input variables (TRIGGERS_SPEC 4) and their types. The world writes all of them every instant.</summary>
    public static readonly IReadOnlyDictionary<string, string> Inputs = BuildInputs();

    /// <summary>The world's output variables and their types: the program writes them, the world reads them.</summary>
    public static readonly IReadOnlyDictionary<string, string> Outputs = new Dictionary<string, string> { ["Screen"] = "DrawList" };

    /// <summary>Every built-in variable: inputs and outputs.</summary>
    public static readonly IReadOnlyDictionary<string, string> Variables = Inputs.Concat(Outputs).ToDictionary(kv => kv.Key, kv => kv.Value);

    private static Dictionary<string, string> BuildInputs()
    {
        var inputs = new Dictionary<string, string>
        {
            ["Time"] = "float",
            ["DeltaTime"] = "float",
            ["FrameCount"] = "long",
            ["ScreenWidth"] = "int",
            ["ScreenHeight"] = "int",
            ["RunSeed"] = "long",
            ["Started"] = "bool",
            ["Clients"] = "ImmutableArray<ClientInput>",
        };
        foreach (var key in Enum.GetValues<Key>())
            if (key != Key.None) inputs["Key" + key] = "bool";
        return inputs;
    }

    public const string Screen = "Screen";

    /// <summary>The name history snapshots and hashes use for the set of live entities (not a program variable).</summary>
    public const string Entities = "Entities";

    public static readonly IReadOnlySet<string> EntityFunctions = new HashSet<string> { "Spawn", "Destroy" };

    /// <summary>The removed seeded-random built-ins: calling them is RP023. They stay reserved names.</summary>
    public static readonly IReadOnlySet<string> RandomFunctions = new HashSet<string> { "RandomFloat", "RandomRange" };

    public static readonly IReadOnlySet<string> ChaosFunctions = new HashSet<string> { "Chaos", "ChaosRange", "ChaosDirection" };

    /// <summary>Helpers that return draw commands.</summary>
    public static readonly IReadOnlySet<string> DrawingFunctions = new HashSet<string>
    {
        "Clear", "Line", "Circle", "CircleLines", "TriangleLines", "RectangleLines", "PolyLines", "Text", "MeasureText",
    };

    /// <summary>Built-ins that were removed and stay declared only so the analyzer can explain.</summary>
    public static readonly IReadOnlySet<string> Removed = new HashSet<string> { "Previous", "Keys", "RandomFloat", "RandomRange" };

    public const string Previous = "Previous";

    /// <summary>The trigger parameter wrapper types.</summary>
    public const string Written = "Written", Changed = "Changed";

    public static bool IsReserved(string name) =>
        Variables.ContainsKey(name) || EntityFunctions.Contains(name) || RandomFunctions.Contains(name) || ChaosFunctions.Contains(name) ||
        DrawingFunctions.Contains(name) || Removed.Contains(name) || name is "ChaosKey" or "RippleProgram" or Written or Changed or Entities ||
        name.StartsWith("__");
}
