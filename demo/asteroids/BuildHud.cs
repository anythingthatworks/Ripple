// Score and remaining lives top left, wave top right. Runs only when one of them (or the screen width) changes.
void BuildHud(int Score, int Lives, int Wave, int ScreenWidth)
{
    var hud = DrawList.Empty + Text($"{Score}", 16, 12, 28, Color.White);
    for (var i = 0; i < Lives; i++)
    {
        var (nose, left, right) = ShipVertices(new Vector2(26 + i * 22, 62), -MathF.PI / 2);
        hud += TriangleLines(nose, left, right, Color.White);
    }
    var wave = $"WAVE {Wave}";
    hud += Text(wave, ScreenWidth - MeasureText(wave, 20) - 16, 16, 20, Color.Gray);
    Hud = hud;
}
