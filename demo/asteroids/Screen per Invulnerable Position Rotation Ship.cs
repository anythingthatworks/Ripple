// The ship blinks while invulnerable and shows a flame while thrusting.
DrawList Screen(in Vector2 Position, in float Rotation, in bool Ship, in bool Invulnerable)
{
    if (Invulnerable && (int)(Time * 8) % 2 == 0) return DrawList.Empty;

    (Vector2 nose, Vector2 left, Vector2 right) = ShipVertices(Position, Rotation);
    DrawList drawing = DrawList.Empty + TriangleLines(nose, left, right, Color.White);
    if (KeyUp && (int)(Time * 20) % 2 == 0)
    {
        Vector2 tail = Position - Heading(Rotation) * 18;
        drawing += Line(Vector2.Lerp(left, right, 0.3f), tail, Color.Orange);
        drawing += Line(Vector2.Lerp(left, right, 0.7f), tail, Color.Orange);
    }
    return drawing;
}
