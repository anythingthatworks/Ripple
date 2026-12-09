// Where the player's view looks, in the world (aboard the dropship the view turns with it).
Vector3 AimDir => InCraft ? Body.ViewDir : LookDir(LookYaw, LookPitch);
