[Output] PlayerCmd Player => new(PlayerVelocity, Walking && Wants.Jump && !Downed, LookYaw, LookPitch, Walking, Downed ? 1 : Tool, InCraft ? 1 : 0, InCraft && Seat != 6, PinAt,
    Downed ? 0.35f : 1.62f);
