// A black disc inside a shimmering accretion disc that fades out toward the edge.
void DrawBlackHole(Written<float> DeltaTime)
{
    if (!BlackHoleEnabled) return;
    var center = new Vector2(ScreenWidth / 2f, ScreenHeight / 2f);
    var drawing = DrawList.Empty;
    for (var i = 0; i < 6; i++)
    {
        var radius = EventHorizon + 5 + i * 5 + 2 * MathF.Sin(Time * 3 + i);
        drawing += CircleLines(center, radius, new Color(255, (byte)(110 + i * 20), 40, (byte)(220 - i * 35)));
    }
    drawing += Circle(center, EventHorizon, Color.Black);
    drawing += CircleLines(center, EventHorizon, Color.Purple);
    Screen += drawing;
}
