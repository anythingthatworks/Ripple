Vector2 HexCenter(WaterMap m, int t) => new(m.HexMeters * (t % m.W + 0.5f * ((t / m.W) & 1)), m.HexMeters * 0.8660254f * (t / m.W));
