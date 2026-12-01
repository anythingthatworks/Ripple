// Hurt: strength below HurtBelow, and stays hurt until HurtUntil while recovering.
bool NeedsRecover(World w, UnitState u)
{
    var on = u.P.Node == "recover";
    return u.Strength / 100 < (on ? w.C.HurtUntil : w.C.HurtBelow);
}
