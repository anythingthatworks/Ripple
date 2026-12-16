// The UI test area: 250 m short of the Red soldier nearest the start, toward the start, the players in a line across (by client id).
Place UiSpot(ServerView s, float at)
{
    Vector3 start = new Vector3(s.StartX, 0, s.StartZ);
    EnemyBody near = s.Enemies.MinBy(e => Vector3.DistanceSquared(e.Position with { Y = 0 }, start));
    if (near is null) return StartPlace(s, at);
    Vector3 flat = near.Position with { Y = 0 };
    Vector3 toStart = Vector3.Normalize(start - flat);
    Vector3 side = new Vector3(-toStart.Z, 0, toStart.X);
    Vector3 p = flat + toStart * 250 + side * ((s.MyId % 8) * 6 - 21);
    return new Place(at, p.X, p.Z);
}
