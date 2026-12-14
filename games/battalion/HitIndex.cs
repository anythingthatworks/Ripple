// The hit boxes as the flying rounds look them up (built once a frame, IndexHits): by body, by unit, and by 100 m cell of where
// they are now, so a round only tests what is near its path.
record HitIndex(System.Collections.Generic.Dictionary<int, Hitbox> ByBody, System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Hitbox>> ByUnit,
    System.Collections.Generic.Dictionary<(int X, int Z), System.Collections.Generic.List<(Hitbox Box, Vector3 P)>> Cells);
