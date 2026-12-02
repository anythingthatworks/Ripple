[Output] CameraCmd Camera => new(Overview || !Server.Me.Exists ? "overview" : Seat == 1 ? "chase" : Seat == 2 ? "gunner" : "player",
    75 - 45 * (Seat == 0 ? Zoom : 0), 55 - 37 * (Seat == 2 ? Zoom : 0), ChaseYaw);
