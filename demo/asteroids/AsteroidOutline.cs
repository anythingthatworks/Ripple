// A lumpy polygon around the asteroid. The bumps come from the asteroid's own rotation,
// so each one keeps the same shape every frame.
ImmutableArray<Vector2> AsteroidOutline(Vector2 center, float radius, float rotation)
{
    const int Corners = 11;
    ImmutableArray<Vector2>.Builder builder = ImmutableArray.CreateBuilder<Vector2>(Corners);
    for (int i = 0; i < Corners; i++)
    {
        float angle = rotation + i * MathF.Tau / Corners;
        float bump = 0.78f + 0.22f * MathF.Sin(i * 2.7f + rotation * 5.3f);
        builder.Add(center + Heading(angle) * radius * bump);
    }
    return builder.MoveToImmutable();
}
