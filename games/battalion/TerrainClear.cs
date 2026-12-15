// Whether the ground leaves a clear line from a to b (sampled every 15 m).
bool TerrainClear(HexMap m, float hm, Vector3 a, Vector3 b)
{
    float d = Vector3.Distance(a, b);
    int n = Math.Max(2, (int)(d / 15));
    for (int i = 1; i < n; i++)
    {
        Vector3 p = Vector3.Lerp(a, b, i / (float)n);
        if (GroundY(m, hm, p.X, p.Z) > p.Y) return false;
    }
    return true;
}
