// What the player wants this frame. Move: X right, Y forward. Look: mouse movement. Aim with AimYawTo/AimPitchTo turns the
// view (or turret) straight to those angles (the bot aims that way). Tool: 1 to 4 picks what the soldier holds (0: no change).
// Lift: climb (1) or descend (-1) when flying the dropship; Flare: the pilot pops a flare. NextKit: the next kit (K); Drag: take hold of a downed
// mate or let go (G); Clear: wipe this player's lines off the hologram map (X); Wheel: zoom the hologram map (notches, in positive);
// Reload: R (a tap checks the magazine by feel, held it swaps for the fullest in the rig). Crouch: Ctrl or mouse 5; Prone: Alt (each toggles).
record Controls(Vector2 Move, bool Sprint, bool Jump, bool Brake, bool Fire, bool Zoom, bool Mount, bool Overview, Vector2 Look,
    bool Aim, float AimYawTo, float AimPitchTo, int Tool = 0, float Lift = 0, bool Flare = false, bool NextKit = false, bool Drag = false, bool Clear = false, float Wheel = 0, bool Reload = false, bool Crouch = false, bool Prone = false);
