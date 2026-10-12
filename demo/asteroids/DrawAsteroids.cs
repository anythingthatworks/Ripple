void DrawAsteroids(in Vector2 Position, in float Radius, in float Rotation, in Size AsteroidSize)
{
    var outline = AsteroidOutline(Position, Radius, Rotation);
    for (var i = 0; i < outline.Length; i++)
        DrawLine(outline[i], outline[(i + 1) % outline.Length], Color.Gray);
}
