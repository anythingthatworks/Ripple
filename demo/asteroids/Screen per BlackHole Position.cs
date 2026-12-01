// A black disc inside a shimmering accretion disc that fades out toward the edge.
DrawList Screen(in Vector2 Position, in bool BlackHole)
{
    var drawing = DrawList.Empty;
    for (var i = 0; i < 6; i++)
    {
        var radius = EventHorizon + 5 + i * 5 + 2 * MathF.Sin(Time * 3 + i);
        drawing += CircleLines(Position, radius, new Color(255, (byte)(110 + i * 20), 40, (byte)(220 - i * 35)));
    }
    drawing += Circle(Position, EventHorizon, Color.Black);
    drawing += CircleLines(Position, EventHorizon, Color.Purple);
    return drawing;
}
