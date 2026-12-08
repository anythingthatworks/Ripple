// A one-shot request from a client: Kind says what ("mount", "dismount", "hit", "cannon", "laser"), Target which unit or body
// (a laser: what the beam hit, Point where, Direction its way and Value its length).
record ClientAction(string Kind, long Target, Vector3 Point, Vector3 Direction, float Value);
