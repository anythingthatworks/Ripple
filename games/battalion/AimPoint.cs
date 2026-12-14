// The point of a hit box standing at p that is aimed at: the middle of a man as he holds himself, or of a vehicle.
Vector3 AimPoint(Hitbox h, Vector3 p) => p + new Vector3(0, h.Kind is UnitType.Inf or UnitType.Player ? EyeUp(h.Stance) * 0.7f : 1.3f, 0);
