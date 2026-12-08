bool Unengaged(World w, UnitState u)
{
    float win = Tc(w, u.Type).UnengagedWindow;
    return Ago(w, u.LastHitT) > win && Ago(w, u.LastFired) > win;
}
