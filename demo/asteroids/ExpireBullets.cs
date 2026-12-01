// Bullets expire.
void ExpireBullets(Written<float> DeltaTime, Entity e, ref float Lifetime)
{
    Lifetime -= DeltaTime.Value;
    if (Lifetime <= 0) Destroy(e);
}
