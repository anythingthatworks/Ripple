DrawList Screen(in Vector2 Position, in float Radius, in float Rotation, in Size AsteroidSize)
{
    ImmutableArray<Vector2> outline = AsteroidOutline(Position, Radius, Rotation);
    DrawList lines = DrawList.Empty;
    for (int i = 0; i < outline.Length; i++)
        lines += Line(outline[i], outline[(i + 1) % outline.Length], Color.Gray);
    return lines;
}
