// Which camera to look through ("player", "chase", "gunner", "overview") and the zoomed fields of view.
record CameraCmd(string Mode, float PlayerFov, float GunnerFov, float ChaseYaw);
