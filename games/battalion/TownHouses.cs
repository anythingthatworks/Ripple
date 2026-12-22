// The houses of the towns. Towns are laid on one street grid over the whole map: blocks 40 m apart with 8 m streets between them, so streets run on from
// one town hex to the next. A block whose middle is in a town hex has four lots of 16 m; most hold a house (one or two storeys; none on a slope over 1.6 m across it), set back 1.5 m from the
// street it faces, the rest are yards. Nothing is built across a main road (RoadFlat). The client's Terrain builds the same houses (TownHouses, with H01).
ImmutableArray<House> TownHouses(HexMap m, float hm)
{
    ImmutableArray<House>.Builder all = ImmutableArray.CreateBuilder<House>();
    if (m.N == 0) return all.ToImmutable();
    float block = 40;
    int nx = (int)(hm * (m.W + 1) / block), nz = (int)(hm * 0.8660254f * m.H / block);
    for (int bz = 0; bz < nz; bz++)
        for (int bx = 0; bx < nx; bx++)
        {
            float cx = (bx + 0.5f) * block, cz = (bz + 0.5f) * block;
            if (m.Feat[HexAt(m, hm, cx, cz)] != Feature.City) continue;
            for (int q = 0; q < 4; q++)
            {
                int sx = q % 2 == 0 ? -1 : 1, sz = q < 2 ? -1 : 1;
                int seed = bx * 7919 + bz * 104729 + q * 31;
                if (Scatter01(seed, 1) < 0.18f) continue; // a yard
                float w = 9 + Scatter01(seed, 2) * 3.5f, d = 8 + Scatter01(seed, 3) * 3.5f;
                bool faceX = Scatter01(seed, 4) < 0.5f;
                int front = faceX ? (sx > 0 ? 1 : 3) : (sz > 0 ? 2 : 0);
                float hx = cx + sx * 8, hz = cz + sz * 8;
                if (faceX) hx = cx + sx * (14.5f - w / 2); else hz = cz + sz * (14.5f - d / 2);
                float[] xs = [hx - w / 2, hx + w / 2, hx - w / 2, hx + w / 2, hx];
                float[] zs = [hz - d / 2, hz - d / 2, hz + d / 2, hz + d / 2, hz];
                bool road = false;
                float top = float.MinValue, low = float.MaxValue;
                for (int k = 0; k < 5; k++)
                {
                    if (RoadFlat(m, hm, xs[k], zs[k]) > 0) road = true;
                    float g = GroundY(m, hm, xs[k], zs[k]);
                    top = MathF.Max(top, g);
                    low = MathF.Min(low, g);
                }
                if (road || top - low > 1.6f) continue; // not across a main road, nor on a steep slope (it would stand on a tall plinth)
                all.Add(new House(hx, hz, w, d, Scatter01(seed, 5) < 0.45f ? 2 : 1, front, top + 0.15f, low - 0.5f, seed));
            }
        }
    return all.ToImmutable();
}
