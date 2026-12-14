// Where a soldier in a fight keeps himself, and how: hidden at Hide (Stance), out at Peek to fire (PeekStance), around a tree
// trunk or a building's corner; with nothing near to hide behind, both are the same place and he lies down or crouches in
// the open. Slot and Foe: his place in the squad and where the enemy was when he chose it (he looks again when they change). Drop: how deep the trench is that he stands in there.
record CoverSpot(Vector2 Hide, Vector2 Peek, int Stance, int PeekStance, Vector2 Slot, Vector2 Foe, float Drop = 0);
