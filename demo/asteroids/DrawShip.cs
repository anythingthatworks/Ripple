// The ship blinks while invulnerable and shows a flame while thrusting.
void DrawShip(Written<float> DeltaTime, in Vector2 Position, in float Rotation, in ShipInfo Ship)
{
    if (Ship.Invulnerable > 0 && (int)(Time * 8) % 2 == 0) return;

    var (nose, left, right) = ShipVertices(Position, Rotation);
    var drawing = DrawList.Empty + TriangleLines(nose, left, right, Color.White);
    if (KeyUp && (int)(Time * 20) % 2 == 0)
    {
        var tail = Position - Heading(Rotation) * 18;
        drawing += Line(Vector2.Lerp(left, right, 0.3f), tail, Color.Orange);
        drawing += Line(Vector2.Lerp(left, right, 0.7f), tail, Color.Orange);
    }
    Screen += drawing;
}
