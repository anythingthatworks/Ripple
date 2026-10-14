void DrawGameOver(Written<float> DeltaTime)
{
    if (!GameOver) return;

    const string Title = "GAME OVER";
    const string Hint = "Press Enter to play again";
    Screen += Text(Title, (ScreenWidth - MeasureText(Title, 48)) / 2, ScreenHeight / 2 - 40, 48, Color.Red);
    Screen += Text(Hint, (ScreenWidth - MeasureText(Hint, 20)) / 2, ScreenHeight / 2 + 20, 20, Color.White);
}
