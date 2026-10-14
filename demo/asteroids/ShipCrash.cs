// A ship crashes when it falls into the black hole (always) or touches an asteroid (unless it is still invulnerable
// after spawning). At most one crash per ship per frame.
void ShipCrash(Written<float> DeltaTime)
{
    var hole = new Vector2(ScreenWidth / 2f, ScreenHeight / 2f);
    foreach (var (ship, info) in Ship)
    {
        if (BlackHoleEnabled && Vector2.Distance(Position[ship], hole) < EventHorizon)
        {
            Crash[ship] = new ShipHit(Position[ship], BlackHole: true);
            continue;
        }
        if (info.Invulnerable > 0) continue;
        foreach (var (rock, _) in AsteroidSize)
        {
            if (!CirclesOverlap(Position[ship], Radius[ship], Position[rock], Radius[rock])) continue;
            Crash[ship] = new ShipHit(Position[ship], BlackHole: false);
            break;
        }
    }
}
