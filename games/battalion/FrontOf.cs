// Where a hex lies against the opening front line: its distance to Blue's nearest entry road less its distance to Red's
// (negative on Blue's side, 0 on the line halfway between them).
int FrontOf(HexMap m, int t) => m.Entries[0].Min(e => Hdist(m, t, e)) - m.Entries[1].Min(e => Hdist(m, t, e));
