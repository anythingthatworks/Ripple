float CoverOf(World w, int t, bool indirect)
{
    Config c = w.C;
    float v = !indirect && ScarStage(w, t) >= 2 ? c.CraterCover : 0;
    if (w.Forest[t]) v += indirect ? c.CoverForestIndirect : c.CoverForestDirect;
    if (w.M.Feat[t] == Feature.City) v += indirect ? c.CoverCityIndirect : c.CoverCityDirect;
    if (w.M.Feat[t] == Feature.Entry) v += c.CoverBase;
    if (Wet(w, t)) v += c.CoverRiver;
    return v;
}
