// Score and remaining lives top left, wave top right.
void DrawHud()
{
    DrawText($"{Score}", 16, 12, 28, Color.White);
    for (var i = 0; i < Lives; i++)
    {
        var (nose, left, right) = ShipVertices(new Vector2(26 + i * 22, 62), -MathF.PI / 2);
        DrawTriangleLines(nose, left, right, Color.White);
    }
    var wave = $"WAVE {Wave}";
    DrawText(wave, ScreenWidth - MeasureText(wave, 20) - 16, 16, 20, Color.Gray);
}
