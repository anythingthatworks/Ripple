// A side learns (or relearns) where an enemy unit is: seen now, or only heard (a rough area of errR hexes around tile).
void Upsert(World w, FacW f, UnitState e, bool seen, ImmutableArray<int> sources, int tile, bool heard, int errR)
{
    f.Contacts.TryGetValue(e.Id, out Contact old);
    float moved = old is null || old.Tile != tile ? w.T : old.MovedT;
    f.Contacts[e.Id] = new Contact(e.Id, e.Type, e.Side, tile, old?.FirstT ?? w.T, moved, w.T, seen, heard, sources, e.Strength, 0, errR);
}
