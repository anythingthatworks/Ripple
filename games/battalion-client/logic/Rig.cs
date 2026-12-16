// The chest rig for the host to draw: the rounds in each pouch's magazine (0: the pouch is empty), each holding Cap, the magazine in the gun,
// how far a swap has gone (0..1; -1 none), and whether the magazine is out in his hand to look at.
[Output] RigView Rig => new(Mags, MagIn, MagCap(Server.Me.Kit), MagCount(Server.Me.Kit), ReloadStart < 0 ? -1 : Math.Clamp((Time - ReloadStart) / ReloadTime(Server.Me.Kit), 0, 1), MagCheck);
