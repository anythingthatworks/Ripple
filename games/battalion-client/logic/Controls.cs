// What the player wants this frame. Move: X right, Y forward. Look: mouse movement. Aim with AimYawTo/AimPitchTo turns the
// view (or turret) straight to those angles (the bot aims that way).
record Controls(Vector2 Move, bool Sprint, bool Jump, bool Brake, bool Fire, bool Zoom, bool Mount, bool Overview, Vector2 Look,
    bool Aim, float AimYawTo, float AimPitchTo);
