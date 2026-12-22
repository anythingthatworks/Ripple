[Output] PlayerCmd Player => new(PlayerVelocity, Walking && Wants.Jump && !Downed && Stance == 0, LookYaw, LookPitch, Walking, Downed ? 1 : Tool, InCraft ? 1 : 0, InCraft && Seat != 6, PinAt,
    Downed ? 0.35f : Stance == 2 ? 0.45f : Stance == 1 ? 1.05f : 1.62f, Sway);
