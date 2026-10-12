// A ship is hit when it falls into the black hole (always) or touches an asteroid (unless it is still invulnerable
// after spawning). At most one hit per ship per frame.
void ShipCrash()
{
    var hole = new Vector2(ScreenWidth / 2f, ScreenHeight / 2f);
    foreach (var (ship, info) in Ship)
    {
        if (BlackHoleEnabled &&
            Vector2.Distance(Position[ship], hole) < EventHorizon)
        {
            ShipHits.Emit(new ShipHit(ship));
            continue;
        }
        if (info.Invulnerable > 0) continue;
        foreach (var (rock, _) in AsteroidSize)
        {
            if (!CirclesOverlap(Position[ship], Radius[ship], Position[rock], Radius[rock])) continue;
            ShipHits.Emit(new ShipHit(ship));
            break;
        }
    }
}
