// The squad of battalion lead with the least supply (for its truck), or lead itself.
int NeediestSquad(World w, int lead)
{
    int best = lead;
    float bf = float.MaxValue;
    foreach (UnitState v in w.U)
    {
        if (!v.Alive || v.Lead != lead || v.Type == UnitType.Log) continue;
        float max = Tc(w, v.Type).MaxSupply;
        float f = max > 0 ? v.Supply / max : 1;
        if (f < bf) { bf = f; best = v.Id; }
    }
    return best;
}
