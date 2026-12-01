bool Passable(World w, UnitType type, int t)
{
    if (w.M.Lake[t] && !w.M.Bridge[t]) return false;
    return !(Wet(w, t) && !IsFoot(type));
}
