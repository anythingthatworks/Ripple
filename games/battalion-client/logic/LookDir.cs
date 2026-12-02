// The direction of a view with this yaw and pitch.
Vector3 LookDir(float yaw, float pitch) => new(-MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));
