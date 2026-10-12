// Wraps a position around the screen edges.
Vector2 Wrap(Vector2 p, int width, int height)
{
    var x = p.X < 0 ? p.X + width : p.X >= width ? p.X - width : p.X;
    var y = p.Y < 0 ? p.Y + height : p.Y >= height ? p.Y - height : p.Y;
    return new Vector2(x, y);
}
