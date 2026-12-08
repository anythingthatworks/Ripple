// Friendlies that can see a unit take damage get a trigger (trucks do not notice players doing it).
void WitnessHit(World w, UnitState t, UnitState a)
{
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState v = ref w.U[i];
        if (!v.Alive || v.Side != t.Side || v.Id == t.Id) continue;
        if (v.Type == UnitType.Log && a.Type == UnitType.Player) continue;
        if (Hdist(w.M, v.Tile, t.Tile) <= w.C.Vision && SeeLine(w, v.Tile, t.Tile)) Trigger(w, ref v, "saw friendly take damage", $"#{t.Id} hit by #{a.Id}");
    }
}
