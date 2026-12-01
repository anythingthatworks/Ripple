// A ship crashes when it falls into a black hole (always) or touches an asteroid (unless it is still invulnerable).
void ShipCrash(Written<float> DeltaTime, Entity e, in bool Ship)
{
    var position = Position[e];
    if (BlackHoles.Any(hole => Vector2.Distance(position, hole) < EventHorizon))
    {
        Crash[e] = new ShipHit(position, BlackHole: true);
        return;
    }
    if (Invulnerable[e]) return;
    foreach (var (rock, _) in AsteroidSize)
    {
        if (!CirclesOverlap(position, ShipRadius, Position[rock], Radius[rock])) continue;
        Crash[e] = new ShipHit(position, BlackHole: false);
        return;
    }
}
