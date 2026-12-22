// Every tree and building as clients draw them (Terrain.BuildTrees and BuildFeatures, the same scatter): per tree a trunk
// and two cylinders for its cone of a crown (which starts above head height), per building a box, and the towns' houses wall by wall. Recomputed when forests
// are shot away.
ObstacleGrid Obstacles
{
    get
    {
        HexMap m = Map;
        const float cell = 25;
        float hm = Settings.HexMeters;
        if (m.N == 0) return new ObstacleGrid(cell, 0, 0, ImmutableArray<ImmutableArray<Obstacle>>.Empty);
        int gw = (int)(hm * (m.W + 1) / cell) + 2;
        int gh = (int)(hm * 0.8660254f * m.H / cell) + 2;
        System.Collections.Generic.List<Obstacle>[] cells = new System.Collections.Generic.List<Obstacle>[gw * gh];
        void Add(Obstacle o)
        {
            float rz = o.Box ? MathF.Abs(o.R * o.Sin) + MathF.Abs(o.HZ * o.Cos) : o.R, rx = o.Box ? MathF.Abs(o.R * o.Cos) + MathF.Abs(o.HZ * o.Sin) : o.R; // a turned box: the square round it
            int i0 = Math.Max(0, (int)((o.X - rx) / cell)), i1 = Math.Min(gw - 1, (int)((o.X + rx) / cell));
            int j0 = Math.Max(0, (int)((o.Z - rz) / cell)), j1 = Math.Min(gh - 1, (int)((o.Z + rz) / cell));
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                    (cells[j * gw + i] ??= new System.Collections.Generic.List<Obstacle>()).Add(o);
        }
        void Building(float x, float z, float sx, float sy, float sz)
        {
            float y = GroundY(m, hm, x, z) - 1;
            Add(new Obstacle(true, x, z, sx / 2, sz / 2, y, y + sy));
        }
        ImmutableArray<bool> forest = Forest.Length == m.N ? Forest : m.Forest;
        int perHex = (int)(34 * hm * hm / 10000);
        int blocks = (int)(9 * hm * hm / 10000);
        for (int t = 0; t < m.N; t++)
        {
            Vector2 c = HexCenter(m, hm, t);
            if (forest[t])
            {
                for (int k = 0; k < perHex; k++)
                {
                    float ang = Scatter01(t, k) * MathF.Tau;
                    float rad = MathF.Sqrt(Scatter01(t, k + 1000)) * hm * 0.55f;
                    float x = c.X + MathF.Cos(ang) * rad;
                    float z = c.Y + MathF.Sin(ang) * rad;
                    float s = 0.8f + Scatter01(t, k + 2000) * 0.7f;
                    float hs = s * (0.9f + Scatter01(t, k + 3000) * 0.5f);
                    float y = GroundY(m, hm, x, z);
                    Add(new Obstacle(false, x, z, 0.35f * s, 0, y, y + 3 * hs));
                    Add(new Obstacle(false, x, z, 2.4f * s, 0, y + 2 * hs, y + 4.5f * hs));
                    Add(new Obstacle(false, x, z, 1.2f * s, 0, y + 4.5f * hs, y + 7 * hs));
                }
            }
            if (m.Feat[t] == Feature.Factory)
            {
                Building(c.X, c.Y, 30, 10, 18);
                Building(c.X + 10, c.Y + 12, 3, 24, 3);
            }
            else if (m.Feat[t] == Feature.Oil)
            {
                Building(c.X, c.Y, 4, 16, 4);
                Building(c.X + 9, c.Y, 8, 5, 8);
            }
        }
        // the towns' houses, piece by piece (rounds go in at the doors and windows; the sills are not in the way)
        foreach (House h in TownHouses(m, hm))
            foreach (HousePart part in HouseParts(h))
                if (part.Kind != 4) Add(new Obstacle(true, h.X + part.C.X * h.Cos - part.C.Z * h.Sin, h.Z + part.C.X * h.Sin + part.C.Z * h.Cos, part.S.X / 2, part.S.Z / 2, part.C.Y - part.S.Y / 2, part.C.Y + part.S.Y / 2, h.Cos, h.Sin));
        return new ObstacleGrid(cell, gw, gh, cells.Select(l => l is null ? ImmutableArray<Obstacle>.Empty : l.ToImmutableArray()).ToImmutableArray());
    }
}
