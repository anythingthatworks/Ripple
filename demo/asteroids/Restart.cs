// Enter on the game over screen starts a new game. Wave 0 tells StartWave to clear the field.
void Restart(bool KeyEnter)
{
    if (!KeyEnter || !GameOver) return;
    Score = 0;
    Lives = StartingLives;
    Wave = 0;
    RoundStart = FrameCount;
}
