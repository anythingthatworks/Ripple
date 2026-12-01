// Starts the next wave once the field is clear, or a new game (wave 0): clear the field and start wave 1.
// Next: starting a wave writes Wave, which FieldClear reads, so it waits a frame; a frame's pause between waves is
// invisible, and it keeps the new wave's own write of Wave from starting another one.
void StartWave(Next<bool> FieldClear)
{
    if (!FieldClear.Value) return;

    foreach (var (old, _) in AsteroidSize) Destroy(old);
    Wave += 1;

    // Chaos keys: this run, this round, this wave. Each asteroid adds its index and a salt per value.
    var wave = Wave;
    var round = Chaos(RunSeed, RoundStart, wave);
    for (var i = 0; i < 3 + wave; i++)
    {
        // Enter from the top or left edge, away from where the ship spawns.
        var start = Chaos(round, i, 1) < 0.5f
            ? new Vector2(ChaosRange(0, ScreenWidth, round, i, 2), 0)
            : new Vector2(0, ChaosRange(0, ScreenHeight, round, i, 3));
        var direction = ChaosRange(0, MathF.Tau, round, i, 4);
        var rock = Spawn();
        Position[rock] = start;
        Velocity[rock] = Heading(direction) * ChaosRange(30, 60 + 10 * wave, round, i, 5);
        Rotation[rock] = direction;
        AsteroidSize[rock] = Size.Large;
    }
}
