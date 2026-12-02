// The Godot yaw that faces from a to b.
float YawTo(Vector3 a, Vector3 b) => MathF.Atan2(-(b.X - a.X), -(b.Z - a.Z));
