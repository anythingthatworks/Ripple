// A black disc inside a shimmering accretion disc that fades out toward the edge.
void DrawBlackHole()
{
    if(!BlackHoleEnabled) return;
    var center = new Vector2(ScreenWidth / 2f, ScreenHeight / 2f);
    for (var i = 0; i < 6; i++)
    {
        var radius = EventHorizon + 5 + i * 5 + 2 * MathF.Sin(Time * 3 + i);
        DrawCircleLines(center, radius, new Color(255, (byte)(110 + i * 20), 40, (byte)(220 - i * 35)));
    }
    DrawCircle(center, EventHorizon, Color.Black);
    DrawCircleLines(center, EventHorizon, Color.Purple);
}
