// The players' vehicle: hull position and heading (from its driver) and turret aim relative to the hull (from its gunner).
record VehicleState(Vector3 Position, float Yaw, float TurretYaw, float TurretPitch);
