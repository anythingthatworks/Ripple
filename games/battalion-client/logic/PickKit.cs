// K: the next kit, near the start (within 150 m of it) or while dead. 
void PickKit(bool WantsKit)
{
    if (!WantsKit) return;
    bool atStart = Vector2.Distance(new Vector2(Body.Player.X, Body.Player.Z), new Vector2(Server.StartX, Server.StartZ)) < 150;
    if (!atStart && !Down)
    {
        KitNote = new Note("change kit at the start, or while dead", Time);
        return;
    }
    KitPicked = KitChoice switch { "rifle" => "mg", "mg" => "at", "at" => "medic", "medic" => "shield", "shield" => "sniper", "sniper" => "leader", _ => "rifle" };
    KitNote = new Note($"kit: {KitName(KitPicked)}", Time);
}
