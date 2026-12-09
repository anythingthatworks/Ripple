// Hurt: the battalion's strength (a lead squad answers for its battalion) below HurtBelow, and it stays hurt until HurtUntil
// while it retreats.
bool NeedsRecover(World w, UnitState u)
{
    bool on = u.P.Node == "retreat";
    return BattalionStrength(w, u) / 100 < (on ? w.C.HurtUntil : w.C.HurtBelow);
}
