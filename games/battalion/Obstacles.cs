// Every tree and building as clients draw them (Terrain.BuildTrees and BuildFeatures, the same scatter): per tree a trunk
// and two cylinders for its cone of a crown (which starts above head height), per building a box. Recomputed when forests
// are shot away.
ObstacleGrid Obstacles
{
    get
    {
        var m = Map;
        const float cell = 25;
        var hm = Settings.HexMeters;
        if (m.N == 0) return new ObstacleGrid(cell, 0, 0, ImmutableArray<ImmutableArray<Obstacle>>.Empty);
        var gw = (int)(hm * (m.W + 1) / cell) + 2;
        var gh = (int)(hm * 0.8660254f * m.H / cell) + 2;
        var cells = new System.Collections.Generic.List<Obstacle>[gw * gh];
        void Add(Obstacle o)
        {
            var rz = o.Box ? o.HZ : o.R;
            int i0 = Math.Max(0, (int)((o.X - o.R) / cell)), i1 = Math.Min(gw - 1, (int)((o.X + o.R) / cell));
            int j0 = Math.Max(0, (int)((o.Z - rz) / cell)), j1 = Math.Min(gh - 1, (int)((o.Z + rz) / cell));
            for (var j = j0; j <= j1; j++)
                for (var i = i0; i <= i1; i++)
                    (cells[j * gw + i] ??= new System.Collections.Generic.List<Obstacle>()).Add(o);
        }
        void Building(float x, float z, float sx, float sy, float sz)
        {
            var y = GroundY(m, hm, x, z) - 1;
            Add(new Obstacle(true, x, z, sx / 2, sz / 2, y, y + sy));
        }
        var forest = Forest.Length == m.N ? Forest : m.Forest;
        var perHex = (int)(34 * hm * hm / 10000);
        var blocks = (int)(9 * hm * hm / 10000);
        for (var t = 0; t < m.N; t++)
        {
            var c = HexCenter(m, hm, t);
            if (forest[t])
            {
                for (var k = 0; k < perHex; k++)
                {
                    var ang = Scatter01(t, k) * MathF.Tau;
                    var rad = MathF.Sqrt(Scatter01(t, k + 1000)) * hm * 0.55f;
                    var x = c.X + MathF.Cos(ang) * rad;
                    var z = c.Y + MathF.Sin(ang) * rad;
                    var s = 0.8f + Scatter01(t, k + 2000) * 0.7f;
                    var hs = s * (0.9f + Scatter01(t, k + 3000) * 0.5f);
                    var y = GroundY(m, hm, x, z);
                    Add(new Obstacle(false, x, z, 0.35f * s, 0, y, y + 3 * hs));
                    Add(new Obstacle(false, x, z, 2.4f * s, 0, y + 2 * hs, y + 4.5f * hs));
                    Add(new Obstacle(false, x, z, 1.2f * s, 0, y + 4.5f * hs, y + 7 * hs));
                }
            }
            if (m.Feat[t] == Feature.City)
            {
                for (var k = 0; k < blocks; k++)
                {
                    var x = c.X + (Scatter01(t, 10 * k) - 0.5f) * hm * 0.75f;
                    var z = c.Y + (Scatter01(t, 10 * k + 5) - 0.5f) * hm * 0.75f;
                    Building(x, z, 8 + Scatter01(t, 10 * k + 1) * 10, 6 + Scatter01(t, 10 * k + 2) * 14, 8 + Scatter01(t, 10 * k + 3) * 10);
                }
            }
            else if (m.Feat[t] == Feature.Factory)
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
        return new ObstacleGrid(cell, gw, gh, cells.Select(l => l is null ? ImmutableArray<Obstacle>.Empty : l.ToImmutableArray()).ToImmutableArray());
    }
}
