// The most urgent of the waiting triggers.
string PrimaryTrigger(ImmutableArray<Trig> reasons)
{
    string[] order = ["took damage", "sees new enemy", "saw friendly take damage", "sees friendly that sees enemy", "volleys fired", "objective complete", "orders released", "spawned"];
    int best = -1;
    foreach (Trig r in reasons) { int i = Array.IndexOf(order, r.Kind); if (i >= 0 && (best < 0 || i < best)) best = i; }
    return best >= 0 ? order[best] : "objective complete";
}
