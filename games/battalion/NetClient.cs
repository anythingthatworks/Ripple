// One connected player's client, as the network host writes it every frame: the body (or vehicle) it controls and where it
// looks and aims, plus the actions it sent since the last frame (delivered in exactly one frame). Roll: the dropship's,
// from its pilot. Kit: what the player chose to carry. Stance on foot: 0 standing, 1 crouching, 2 prone.
record NetClient(int Id, string Name, Vector3 Position, Vector3 Velocity, float Yaw, float Pitch, float AimYaw, float AimPitch, float Roll,
    ImmutableArray<ClientAction> Actions, string Kit = "rifle", int Stance = 0);
