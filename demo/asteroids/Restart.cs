// Enter on the game over screen starts a new game. Wave 0 tells StartWave to clear the field,
// and restoring Lives clears GameOver, which lets SpawnShip bring the ship back.
void Restart()
{
    if (Lives > 0 || !Keys.Pressed(Key.Enter)) return;
    Score = 0;
    Lives = 4;
    Wave = 0;
    RoundStart = FrameCount;
}
