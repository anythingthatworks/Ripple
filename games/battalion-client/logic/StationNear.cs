// The station aboard within reach of a body at a (the dropship's frame): the cockpit (3), a door gun (4, 5), the chin gun (8) or a bench (7)
// with where the body sits on it, skipping stations someone else has; seat 0 when none is.
(int Seat, Vector3 Spot) StationNear(Vector3 a, CraftInfo k, int me)
{
    (int Seat, Vector3 Spot)[] all =
    [
        (3, StationSpot(3)), (4, StationSpot(4)), (5, StationSpot(5)), (8, StationSpot(8)),
        (7, new Vector3(-1.85f, 0.18f, 3.0f)), (7, new Vector3(-1.85f, 0.18f, 4.0f)), (7, new Vector3(1.85f, 0.18f, 3.0f)), (7, new Vector3(1.85f, 0.18f, 4.0f)),
    ];
    (int Seat, Vector3 Spot) best = (0, Vector3.Zero);
    float bestD = 1.6f;
    foreach ((int seat, Vector3 spot) in all)
    {
        int holder = seat == 3 ? k.Pilot : seat == 4 ? k.GunL : seat == 5 ? k.GunR : seat == 8 ? k.ChinGunner : -1;
        if (holder >= 0 && holder != me) continue;
        float d = new Vector2(spot.X - a.X, spot.Z - a.Z).Length();
        if (d < bestD) (best, bestD) = ((seat, spot), d);
    }
    return best;
}
