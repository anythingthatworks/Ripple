[Output] HudView Hud => new(HudText, Down ? (Server.Craft.Exists && !Server.Craft.Lost ? "DEAD - you come back aboard the gunship" : "DEAD - when the new gunship comes")
    : Downed ? $"DOWN  {Server.Me.Bleed:0} s   fight on: a medic can get you up" + (DraggedBy is not null ? " - " + DraggedBy.Name + " is dragging you" : "")
    : ReviveStart >= 0 ? $"GETTING HIM UP  {MathF.Min(100, (Time - ReviveStart) / 3 * 100):0}%" : Alarm != "" ? Alarm : LatestNote, Time - HitAt < 0.25f,
    MathF.Max(0, MathF.Min(0.6f, LastHurt.Amount / 60f + 0.15f) - (Time - LastHurt.At)), string.Join("\n", Server.Events.Take(8)));
