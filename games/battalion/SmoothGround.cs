// Height blended between hex centres (smoothstep over the rows and columns of centres), as the client's Terrain does it,
// and how much of the rolling hills shows there: none at river, lake and bridge hexes, so water stays level.
(float H, float Hills) SmoothGround(HexMap m, float hm, float x, float z)
{
    float f = z / (hm * 0.8660254f);
    int r0 = (int)MathF.Floor(f);
    float t = f - r0;
    (float H, float W) At(int r, int c)
    {
        r = Math.Clamp(r, 0, m.H - 1);
        c = Math.Clamp(c, 0, m.W - 1);
        return (CenterGround(m, r, c), m.River[r * m.W + c] ? 0f : 1f);
    }
    (float H, float W) RowH(int r)
    {
        float xr = x / hm - 0.5f * (((r % 2) + 2) % 2);
        int c = (int)MathF.Floor(xr);
        float fa = xr - c;
        fa = fa * fa * (3 - 2 * fa);
        (float H, float W) a = At(r, c);
        (float H, float W) b = At(r, c + 1);
        return (a.H + (b.H - a.H) * fa, a.W + (b.W - a.W) * fa);
    }
    t = t * t * (3 - 2 * t);
    (float H, float W) low = RowH(r0);
    (float H, float W) high = RowH(r0 + 1);
    return (low.H + (high.H - low.H) * t, (low.W + (high.W - low.W) * t) * Hills(m, x, z));
}
