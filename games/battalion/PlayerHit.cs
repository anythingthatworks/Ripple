// A hit a player's client reported on unit target: damage is per body (a rifle does nothing to armour), so the platoon loses
// damage ÷ bodies of strength. It works on the AI like any hit.
void PlayerHit(World w, int shooterId, int targetId, float damage, bool cannon)
{
    if (!HasUnit(w, shooterId) || !HasUnit(w, targetId)) return;
    ref UnitState a = ref Un(w, shooterId);
    ref UnitState t = ref Un(w, targetId);
    if (a.Side == t.Side) return;
    TypeCfg tt = Tc(w, t.Type);
    if (tt.Hard && !cannon) return;
    float dmg = damage / Math.Max(1, tt.Bodies) * (t.Type == UnitType.Player ? 1 : 1);
    a.LastFired = w.T;
    a.Revealed = true;
    ApplyHit(w, ref a, ref t, dmg);
}
