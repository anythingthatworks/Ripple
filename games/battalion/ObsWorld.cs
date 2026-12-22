// A point in a box obstacle's own frame (along its X, along its Z, from its middle) on the ground (x, z).
Vector2 ObsWorld(Obstacle o, Vector2 l) => new Vector2(o.X + l.X * o.Cos - l.Y * o.Sin, o.Z + l.X * o.Sin + l.Y * o.Cos);
