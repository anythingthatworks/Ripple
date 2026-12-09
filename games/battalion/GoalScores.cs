// Every objective a unit could choose and how PickGoal scores it: score = value × typeF ÷ (1 + dist/DistScale +
// resistance/ResScale) × crowd × stick, over objectives to CAPTURE (not ours) or DEFEND (ours, enemy known near).
// Resistance = known enemy power near the centre + ResScale × threat there. Kept with its terms, for the decision view.
ImmutableArray<GoalScore> GoalScores(World w, UnitState u)
{
    Config c = w.C;
    FacW f = w.F[u.Side];
    ImmutableArray<GoalScore>.Builder all = ImmutableArray.CreateBuilder<GoalScore>();
    foreach (Objective o in w.M.Objs)
    {
        if (o.Kind is ObjKind.Bridge or ObjKind.Junction) continue;
        string ctl = ObjControl(w, u.Side, o);
        float en = 0;
        foreach (Contact k in f.Contacts.Values)
            if (k.Type != UnitType.Log && !k.Heard && Ago(w, k.T) <= c.Contact * 3 && Hdist(w.M, k.Tile, o.Center) <= c.OddsRadius + 1)
                en += Pow(w, k.Type) * k.Strength / 100;
        string mode;
        if (ctl != "ours") { if (o.Kind == ObjKind.Entry && o.Home == u.Side) continue; mode = "CAPTURE"; }
        else if (en > 0) mode = "DEFEND";
        else continue;
        float res = en + c.ResScale * f.Th[o.Center];
        float val = o.Kind switch { ObjKind.Entry => c.ValEntry, ObjKind.City => c.ValCity, ObjKind.Factory => c.ValFactory, ObjKind.Oil => c.ValOil, _ => 0 };
        if (val == 0) continue;
        (float P, int Inf) cm = Committed(w, u.Side, o.Id, u.Id);
        float need = Math.Max(1, en * c.V2AttackOdds);
        int dist = Hdist(w.M, u.Tile, o.Center);
        float typeF = mode == "CAPTURE" && u.Type != UnitType.Inf && cm.Inf == 0 ? 0.5f : 1;
        float crowd = cm.P >= need ? c.Crowd : 1;
        float stick = u.GoalId == o.Id && u.GoalMode == mode ? c.Stick : 1;
        float score = Rnd2(val * typeF / (1 + dist / c.DistScale + res / c.ResScale) * crowd * stick);
        all.Add(new GoalScore(o.Id, mode, score, val, typeF, dist, res, crowd, stick));
    }
    return all.ToImmutable();
}
