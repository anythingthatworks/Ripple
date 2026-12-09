// Clear of the dropship (its frame): out past a door, or fallen below it.
bool OutOfCraft(Vector3 a) => MathF.Abs(a.X) > 2.9f || a.Y < -1.5f || a.Z > 6 || a.Z < -9;
