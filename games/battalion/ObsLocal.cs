// A ground point p (x, z) in a box obstacle's own frame: along its X axis, along its Z axis, from its middle.
Vector2 ObsLocal(Obstacle o, Vector2 p)
{
    float dx = p.X - o.X, dz = p.Y - o.Z;
    return new Vector2(dx * o.Cos + dz * o.Sin, -dx * o.Sin + dz * o.Cos);
}
