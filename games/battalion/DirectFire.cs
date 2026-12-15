// Direct fire from exact positions (halfway between hexes counts half a hex), at enemies the side sees in range that its men have a clear shot at
// (canHit: not behind a wall, trees or a rise); with none it looks again in a second.
//  An infantry squad fires every four seconds at the best soft target: heavily for the first half minute, or when it is close, then slower to save ammunition;
//  its launcher sends a rocket at armour every third time (about five a minute), and while it has plenty every third, with high explosive, at men and trucks within 500 m,
//  if the man with it has a clear shot himself (canHit's last argument). Bullets do nothing to armour, so nobody wastes them on it.
//  A tank fires its main gun every eight seconds at armour; at men and trucks its machine gun every five, and the main gun every third time.
void DirectFire(World w, ref UnitState u, Func<UnitState, UnitState, bool, bool> canHit)
{
    if (u.Cool > 0) return;
    bool foot = u.Type == UnitType.Inf;
    System.Collections.Generic.List<(float Score, int Ix, float D)> inReach = new System.Collections.Generic.List<(float Score, int Ix, float D)>();
    for (int j = 0; j < w.U.Length; j++)
    {
        UnitState e = w.U[j];
        if (!e.Alive || e.Side == u.Side || e.Ride >= 0 || e.BleedUntil >= 0) continue; // a downed player is no target (stray rounds can still find him)
        float d = UDist(w, u, e);
        if (d > RangeOf(w, u.Type, u.Tile, e.Tile) + 1e-6f) continue;
        if (!CanSpot(w, u, e)) continue;
        bool hard = Tc(w, e.Type).Hard;
        // its plan's target first; and rather the one it is firing at than one as good; tanks rather armour
        inReach.Add((FireScore3(w, u, e, d) - (e.Id == u.P.Target ? 1000 : 0) - (e.Id == u.AimUnit ? 2 : 0) - (hard && !foot ? 12 : 0), j, d));
    }
    if (Ago(w, u.LastFired) > 30) u.Volleys = 0;
    float second = w.C.Pace; // cooldowns run at the battle's pace
    UnitState u0 = u;
    (int Ix, float D) Best(bool? hard, bool launcher = false)
    {
        foreach ((float _, int j, float d) in inReach.Where(x => hard is null || Tc(w, w.U[x.Ix].Type).Hard == hard).OrderBy(x => x.Score).ThenBy(x => x.Ix).Take(6))
            if (canHit(u0, w.U[j], launcher)) return (j, d);
        return (-1, 0);
    }
    (int at, float far) = Best(foot ? false : null);
    bool fired = false;
    void Shoot(ref UnitState me, string kind, int target, bool heavy, float cost)
    {
        UnitState t = w.U[target];
        w.Fx.Add(new FxRec(w.T, kind, me.Id, t.Id, t.Tile, me.Side, heavy, false, false)); // rounds: the damage is done when they hit (LandImpacts)
        me.Supply -= cost;
        if (!fired) me.AimUnit = t.Id; // the launcher's target comes first: the squad faces it
        fired = true;
    }
    if (foot)
    {
        if (u.Volleys % 3 == 0 && u.Supply >= w.C.RocketCost)
        {
            (int tank, float _) = Best(true, true);
            if (tank >= 0) Shoot(ref u, "rocket", tank, true, w.C.RocketCost);
        }
        if (!fired && u.Volleys % 3 == 1 && u.Supply >= w.C.RocketKeep)
        {
            (int soft, float off) = Best(false, true);
            if (soft >= 0 && off <= w.C.RocketSoft)
            {
                Shoot(ref u, "rocket", soft, true, w.C.RocketCost);
                (at, far) = (soft, off);
            }
        }
        bool heavy = u.Volleys < 8 || far <= 3;
        float cost = heavy ? w.C.HeavyCost : w.C.SteadyCost;
        if (at >= 0 && u.Supply >= cost) Shoot(ref u, "shot", at, heavy, cost);
        u.Cool = fired ? 4 * second * (1 + 0.5f * u.Supp) : second;
        if (!fired && inReach.Count > 0 && u.Supply >= w.C.RocketCost) u.Volleys++; // armour in reach: the launcher's turn comes round
    }
    else
    {
        bool hard = at >= 0 && Tc(w, w.U[at].Type).Hard;
        bool main = (hard || u.Volleys % 3 == 0) && u.Supply >= w.C.ShellCost;
        if (at >= 0 && (main || !hard) && u.Supply >= w.C.CoaxCost) Shoot(ref u, "shot", at, main, main ? w.C.ShellCost : w.C.CoaxCost);
        u.Cool = fired ? (hard ? 8 : 5) * second * (1 + 0.5f * u.Supp) : second;
    }
    if (!fired) return;
    u.Volleys++;
    u.LastFired = w.T;
    u.Revealed = true;
    AmmoUsed(w, ref u);
}
