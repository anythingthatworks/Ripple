// Inside the dropship's hull (its frame): over the floor, under the roof, between the walls.
bool InBay(Vector3 a) => MathF.Abs(a.X) < 2.3f && a.Z > -7.1f && a.Z < 4.5f && a.Y > 0.2f && a.Y < 3.2f;
