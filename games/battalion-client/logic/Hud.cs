[Output] HudView Hud => new(HudText, Down ? (Server.Craft.Exists && !Server.Craft.Lost ? "DOWN - you come back aboard the gunship" : "DOWN") : Alarm != "" ? Alarm : LatestNote, Time - HitAt < 0.25f,
    MathF.Max(0, MathF.Min(0.6f, LastHurt.Amount / 60f + 0.15f) - (Time - LastHurt.At)), string.Join("\n", Server.Events.Take(8)));
