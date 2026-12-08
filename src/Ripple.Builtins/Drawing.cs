using System.Collections;
using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Ripple.Builtins;

/// <summary>One thing to draw. Functions build them with the drawing helpers (<c>Circle</c>, <c>Line</c>, <c>Text</c>, …) and add them to <c>Screen</c>.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "draw")]
[JsonDerivedType(typeof(ClearCommand), "clear")]
[JsonDerivedType(typeof(LineCommand), "line")]
[JsonDerivedType(typeof(CircleCommand), "circle")]
[JsonDerivedType(typeof(CircleLinesCommand), "circleLines")]
[JsonDerivedType(typeof(TriangleLinesCommand), "triangleLines")]
[JsonDerivedType(typeof(RectangleLinesCommand), "rectangleLines")]
[JsonDerivedType(typeof(PolyLinesCommand), "polyLines")]
[JsonDerivedType(typeof(TextCommand), "text")]
public abstract record DrawCommand
{
    /// <summary>Draws the command on a surface.</summary>
    public abstract void Render(IDrawing surface);

    /// <summary>Two commands drawn one after the other.</summary>
    public static DrawList operator +(DrawCommand a, DrawCommand b) => DrawList.Empty + a + b;
}

public sealed record ClearCommand(Color Color) : DrawCommand
{
    public override void Render(IDrawing surface) => surface.ClearBackground(Color);
}

public sealed record LineCommand(Vector2 Start, Vector2 End, Color Color) : DrawCommand
{
    public override void Render(IDrawing surface) => surface.DrawLine(Start, End, Color);
}

public sealed record CircleCommand(Vector2 Center, float Radius, Color Color) : DrawCommand
{
    public override void Render(IDrawing surface) => surface.DrawCircle(Center, Radius, Color);
}

public sealed record CircleLinesCommand(Vector2 Center, float Radius, Color Color) : DrawCommand
{
    public override void Render(IDrawing surface) => surface.DrawCircleLines(Center, Radius, Color);
}

public sealed record TriangleLinesCommand(Vector2 A, Vector2 B, Vector2 C, Color Color) : DrawCommand
{
    public override void Render(IDrawing surface) => surface.DrawTriangleLines(A, B, C, Color);
}

public sealed record RectangleLinesCommand(int X, int Y, int Width, int Height, Color Color) : DrawCommand
{
    public override void Render(IDrawing surface) => surface.DrawRectangleLines(X, Y, Width, Height, Color);
}

public sealed record PolyLinesCommand(Vector2 Center, int Sides, float Radius, float RotationDegrees, Color Color) : DrawCommand
{
    public override void Render(IDrawing surface) => surface.DrawPolyLines(Center, Sides, Radius, RotationDegrees, Color);
}

public sealed record TextCommand(string Text, int X, int Y, int FontSize, Color Color) : DrawCommand
{
    public override void Render(IDrawing surface) => surface.DrawText(Text, X, Y, FontSize, Color);
}

/// <summary>
/// An immutable list of draw commands: the type of the world output <c>Screen</c> (TRIGGERS_SPEC 4). <c>+</c> appends, so
/// several functions adding to <c>Screen</c> in one instant merge like any additive variable; draw order is the order
/// the additions settle in (schedule order).
/// </summary>
public sealed class DrawList : IEquatable<DrawList>, IReadOnlyList<DrawCommand>
{
    public static readonly DrawList Empty = new(ImmutableList<DrawCommand>.Empty);

    private readonly ImmutableList<DrawCommand> _commands;

    private DrawList(ImmutableList<DrawCommand> commands) => _commands = commands;

    [JsonConstructor]
    public DrawList(IEnumerable<DrawCommand> commands) : this(commands.ToImmutableList()) { }

    public int Count => _commands.Count;
    public DrawCommand this[int index] => _commands[index];

    public static DrawList operator +(DrawList list, DrawCommand command) => new((list ?? Empty)._commands.Add(command));
    public static DrawList operator +(DrawList list, DrawList more) => new((list ?? Empty)._commands.AddRange(more ?? Empty));

    /// <summary>A single command is a draw list of one.</summary>
    public static implicit operator DrawList(DrawCommand command) => Empty + command;

    /// <summary>Draws every command in order.</summary>
    public void Render(IDrawing surface)
    {
        foreach (DrawCommand command in _commands) command.Render(surface);
    }

    public IEnumerator<DrawCommand> GetEnumerator() => _commands.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Equals(DrawList? other) => other is not null && (ReferenceEquals(this, other) || _commands.SequenceEqual(other._commands));
    public override bool Equals(object? obj) => Equals(obj as DrawList);
    public override int GetHashCode() => _commands.Count;
    public override string ToString() => $"DrawList({Count})";
}
