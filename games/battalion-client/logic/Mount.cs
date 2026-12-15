// E: on foot, gets into the IFV (within 8 m: the first in drives, the next takes the turret) or boards the dropship (within
// 12 m); in the IFV, gets out. Aboard the dropship, takes the cockpit, a door gun or a bench within reach, or leaves it.
void Mount(bool WantsMount)
{
    if (!WantsMount || Downed) return;
    float t = Time;
    if (Seat == 0 && Server.Me.Kit == "medic" && NearDowned is not null) return; // E is for getting him up (Revive)
    int seat = Seat;
    if (seat == 1 || seat == 2)
    {
        MountSent = new Sent(t, [new ClientAction("dismount", 0, Vector3.Zero, Vector3.Zero, 0)]);
        return;
    }
    CraftInfo k = Server.Craft;
    if (seat >= 3)
    {
        if (!InCraft) return;
        if (seat != 6)
        {
            MountSent = new Sent(t, [new ClientAction("seat", k.Id, Vector3.Zero, Vector3.Zero, 6)]);
            return;
        }
        (int want, Vector3 spot) = StationNear(Body.Aboard, k, Server.MyId);
        if (want == 0)
        {
            MountNote = new Note("walk up to the cockpit, a door gun or a bench (E), or step out of a door", t);
            return;
        }
        if (want == 7) BenchSpot = spot;
        MountSent = new Sent(t, [new ClientAction("seat", k.Id, spot, Vector3.Zero, want)]);
        return;
    }
    VehicleInfo v = Server.Vehicle;
    float toVeh = v.Exists && !v.Down ? Vector3.Distance(Body.Player, Body.Vehicle) : 9999;
    float toCraft = k.Exists ? Vector3.Distance(Body.Player, Body.Craft) : 9999;
    if (toVeh < 8 && toVeh <= toCraft)
        MountSent = new Sent(t, [new ClientAction("mount", v.Id, Vector3.Zero, Vector3.Zero, 0)]);
    else if (toCraft < 12)
        MountSent = new Sent(t, [new ClientAction("board", k.Id, Vector3.Zero, Vector3.Zero, 0)]);
    else MountNote = new Note("get closer to the IFV or the dropship (E)", t);
}
