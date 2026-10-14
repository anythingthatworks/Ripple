// Every hit adds its points, so two hits in one frame both count.
void ScoreOnHit(Entity e, Written<AsteroidHit> Hit)
{
    Score += Points(Hit.Value.Size);
}
