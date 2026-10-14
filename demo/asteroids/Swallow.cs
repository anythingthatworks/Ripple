// Asteroids and bullets that cross the event horizon vanish: no points, no pieces. (A ship falling in is a crash; see
// ShipCrash.)
void Swallow(Written<float> DeltaTime)
{
    if (!BlackHoleEnabled) return;

    var center = new Vector2(ScreenWidth / 2f, ScreenHeight / 2f);
    foreach (var (rock, _) in AsteroidSize)
        if (Vector2.Distance(Position[rock], center) < EventHorizon) Destroy(rock);
    foreach (var (bullet, _) in Bullet)
        if (Vector2.Distance(Position[bullet], center) < EventHorizon) Destroy(bullet);
}
