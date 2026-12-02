// The direction a Godot yaw faces, on the ground.
Vector3 Forward(float yaw) => new(-MathF.Sin(yaw), 0, -MathF.Cos(yaw));
