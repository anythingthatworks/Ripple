// Score and remaining lives top left, wave top right, and the game over message.
DrawList Screen
{
    get
    {
        DrawList hud = DrawList.Empty + Text(ScoreText, 16, 12, 28, Color.White);
        for (int i = 0; i < Lives; i++)
        {
            (Vector2 nose, Vector2 left, Vector2 right) = ShipVertices(new Vector2(26 + i * 22, 62), -MathF.PI / 2);
            hud += TriangleLines(nose, left, right, Color.White);
        }
        hud += Text(WaveText, ScreenWidth - MeasureText(WaveText, 20) - 16, 16, 20, Color.Gray);
        if (GameOver)
        {
            const string Title = "GAME OVER";
            const string Hint = "Press Enter to play again";
            hud += Text(Title, (ScreenWidth - MeasureText(Title, 48)) / 2, ScreenHeight / 2 - 40, 48, Color.Red);
            hud += Text(Hint, (ScreenWidth - MeasureText(Hint, 20)) / 2, ScreenHeight / 2 + 20, 20, Color.White);
        }
        return hud;
    }
}
