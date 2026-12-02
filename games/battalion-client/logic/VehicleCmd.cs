// The IFV from this client: driven here (speed, heading) or aimed here (turret angles relative to the hull).
record VehicleCmd(bool Drive, bool Gun, float Speed, float Yaw, float TurretYaw, float TurretPitch);
