// The waiting triggers, most urgent first (each kind once): danger, then contact, then supply, then the end of a plan.
ImmutableArray<string> TriggerOrder(ImmutableArray<Trig> reasons)
{
    string[] order = ["took damage", "shelled", "sees new enemy", "saw friendly take damage", "sees friendly that sees enemy", "used ammo"];
    return reasons.Select(r => r.Kind).Distinct().OrderBy(k => Array.IndexOf(order, k) is int i && i >= 0 ? i : order.Length).ToImmutableArray();
}
