// Height blended between hex centres (smoothstep over the rows and columns of centres), as the client's Terrain does it.
float SmoothGround(HexMap m, float hm, float x, float z)
{
    float f = z / (hm * 0.8660254f);
    int r0 = (int)MathF.Floor(f);
    float t = f - r0;
    float RowH(int r)
    {
        float xr = x / hm - 0.5f * (((r % 2) + 2) % 2);
        int c = (int)MathF.Floor(xr);
        float fa = xr - c;
        fa = fa * fa * (3 - 2 * fa);
        float a = CenterGround(m, r, c);
        return a + (CenterGround(m, r, c + 1) - a) * fa;
    }
    t = t * t * (3 - 2 * t);
    float low = RowH(r0);
    return low + (RowH(r0 + 1) - low) * t;
}
