// A hex centre in metres: x east (columns), z south (rows); neighbouring centres are HexMeters apart.
Vector2 HexCenter(HexMap m, float hm, int t) => new(hm * (m.Col[t] + 0.5f * (m.Row[t] & 1)), hm * 0.8660254f * m.Row[t]);
