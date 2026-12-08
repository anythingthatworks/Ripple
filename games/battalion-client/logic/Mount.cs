// E gets in (within 8 m of the IFV: the first in drives, the next takes the turret) or out.
void Mount(bool WantsMount)
{
    if (!WantsMount) return;
    if (Seat != 0)
    {
        MountSent = new Sent(Time, [new ClientAction("dismount", 0, Vector3.Zero, Vector3.Zero, 0)]);
        return;
    }
    VehicleInfo v = Server.Vehicle;
    if (v.Exists && !v.Down && Vector3.Distance(Body.Player, Body.Vehicle) < 8)
        MountSent = new Sent(Time, [new ClientAction("mount", v.Id, Vector3.Zero, Vector3.Zero, 0)]);
    else MountNote = new Note("get closer to the vehicle to mount (E)", Time);
}
