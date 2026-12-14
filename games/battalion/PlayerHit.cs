// A hit a player's client reported on a body of unit target (body -1: on the unit itself): the body loses damage, its unit its share of it (a rifle does
// nothing to armour). It works on the AI like any hit.
void PlayerHit(World w, FireField field, PlayerShot s)
{
    if (!HasUnit(w, s.Shooter) || !HasUnit(w, s.Target)) return;
    ref UnitState a = ref Un(w, s.Shooter);
    ref UnitState t = ref Un(w, s.Target);
    if (a.Side == t.Side || (Tc(w, t.Type).Hard && !s.Cannon)) return;
    float loss = s.Damage;
    if (s.Body >= 0)
    {
        if (!field.Hp.TryGetValue(s.Body, out float hp) || hp <= 0) return;
        loss = hp - loss < 1 ? hp : loss;
        field.Hp[s.Body] = hp - loss;
        loss /= Tc(w, t.Type).Bodies;
    }
    a.LastFired = w.T;
    a.Revealed = true;
    ApplyHit(w, ref a, ref t, loss);
}
