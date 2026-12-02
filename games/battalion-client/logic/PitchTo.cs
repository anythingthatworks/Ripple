float PitchTo(Vector3 a, Vector3 b) => MathF.Atan2(b.Y - a.Y, new Vector2(b.X - a.X, b.Z - a.Z).Length());
