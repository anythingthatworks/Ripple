// Enter on the game over screen starts a new game. Wave 0 tells StartWave to clear the field,
// and restoring Lives clears GameOver, which lets SpawnShip bring the ship back.
void Restart(bool KeyEnter)
{
    if (!KeyEnter || Lives > 0) return;
    Score = 0;
    Lives = StartingLives;
    Wave = 0;
    RoundStart = FrameCount;
}
