// Whether a road runs between neighbouring hexes a and b.
bool RoadE(HexMap m, int a, int b) => m.RoadEdges.Contains((long)Math.Min(a, b) * m.N + Math.Max(a, b));
