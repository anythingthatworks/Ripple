// A hit a player's client reported on unit target: damage is per body (a rifle does nothing to armour), so the platoon loses
// damage ÷ bodies of strength. It works on the AI like any hit.
void PlayerHit(World w, int shooterId, int targetId, float damage, bool cannon)
{
    if (!HasUnit(w, shooterId) || !HasUnit(w, targetId)) return;
    ref var a = ref Un(w, shooterId);
    ref var t = ref Un(w, targetId);
    if (a.Side == t.Side) return;
    var tt = Tc(w, t.Type);
    if (tt.Hard && !cannon) return;
    var dmg = damage / Math.Max(1, tt.Bodies) * (t.Type == UnitType.Player ? 1 : 1);
    a.LastFired = w.T;
    a.Revealed = true;
    w.Fx.Add(new FxRec(w.T, cannon ? "cannon" : "shot", a.Id, t.Id, t.Tile, a.Side));
    ApplyHit(w, ref a, ref t, dmg);
}
