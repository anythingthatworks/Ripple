void ExpireBullets(Entity e, ref float Lifetime)
{
    Lifetime -= DeltaTime;
    if (Lifetime <= 0) Destroy(e);
}
