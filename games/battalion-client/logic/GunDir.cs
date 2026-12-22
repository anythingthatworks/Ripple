// Where the gun points: the view's direction turned by the sway (on foot; aboard the dropship, the view's).
Vector3 GunDir => InCraft ? AimDir : LookDir(LookYaw - Sway.X, LookPitch + Sway.Y);
