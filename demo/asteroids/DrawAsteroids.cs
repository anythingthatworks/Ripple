void DrawAsteroids(Written<float> DeltaTime, in Vector2 Position, in float Radius, in float Rotation, in Size AsteroidSize)
{
    var outline = AsteroidOutline(Position, Radius, Rotation);
    var lines = DrawList.Empty;
    for (var i = 0; i < outline.Length; i++)
        lines += Line(outline[i], outline[(i + 1) % outline.Length], Color.Gray);
    Screen += lines;
}
