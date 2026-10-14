// Starts the next wave once the field is clear. Wave 0 means "new game": clear the field and start wave 1.
void StartWave(Written<float> DeltaTime)
{
    if (Wave > 0 && AsteroidSize.Count > 0) return;

    foreach (var (old, _) in AsteroidSize) Destroy(old);
    Wave += 1;
    BlackHoleEnabled = Wave > 1;

    // Chaos keys: this run, this round, this wave. Each asteroid adds its index and a salt per value.
    var round = Chaos(RunSeed, RoundStart, Wave);
    for (var i = 0; i < 3 + Wave; i++)
    {
        // Enter from the top or left edge, away from where the ship spawns.
        var start = Chaos(round, i, 1) < 0.5f
            ? new Vector2(ChaosRange(0, ScreenWidth, round, i, 2), 0)
            : new Vector2(0, ChaosRange(0, ScreenHeight, round, i, 3));
        var direction = ChaosRange(0, MathF.Tau, round, i, 4);
        var rock = Spawn();
        Position[rock] = start;
        Velocity[rock] = Heading(direction) * ChaosRange(30, 60 + 10 * Wave, round, i, 5);
        Rotation[rock] = direction;
        AsteroidSize[rock] = Size.Large;
        Radius[rock] = AsteroidRadius(Size.Large);
    }
}
