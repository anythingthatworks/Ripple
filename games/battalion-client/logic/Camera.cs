// Which camera shows the world: the overview, the IFV's chase or gunner view, the dropship's chase view (flying it), a door
// gun's sights, the view of a body aboard it, or the soldier's own eyes (the sniper's scope: nine times).
[Output] CameraCmd Camera => new(Overview || !Server.Me.Exists ? "overview" : Seat switch
    {
        1 => "chase",
        2 => "gunner",
        3 => "fly",
        4 or 5 or 8 => "door",
        _ => InCraft ? "aboard" : "player",
    },
    75 - (Server.Me.Kit == "sniper" && Tool == 1 ? 67 : 45) * ((Walking && !HoloOut) || Seat == 7 ? Zoom : 0), 55 - 37 * (Seat == 2 || Seat == 4 || Seat == 5 ? Zoom : 0), ChaseYaw);
