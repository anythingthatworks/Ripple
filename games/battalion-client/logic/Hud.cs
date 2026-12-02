[Output] HudView Hud => new(HudText, Down ? "DOWN - respawning" : LatestNote, Time - HitAt < 0.25f,
    MathF.Max(0, MathF.Min(0.6f, LastHurt.Amount / 60f + 0.15f) - (Time - LastHurt.At)), string.Join("\n", Server.Events.Take(8)));
