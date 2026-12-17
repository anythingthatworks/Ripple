// A hit a player's client reported on a body of unit target (body -1: on the unit itself): the body loses damage, its unit its share of it (a rifle does
// nothing to armour). It works on the AI like any hit.
void PlayerHit(World w, FireField field, PlayerShot s)
{
    bool here = HasUnit(w, s.Shooter);
    if ((!here && s.Aboard is null) || !HasUnit(w, s.Target)) return;
    UnitState stand = s.Aboard ?? default;
    ref UnitState a = ref here ? ref Un(w, s.Shooter) : ref stand; // one of the gunship's crew: a stand-in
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
