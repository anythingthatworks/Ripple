// Whether a round from a to b would get there: no ground (sampled every 8 m, the last 3 m excepted) and no tree or
// building in between.
bool ClearShot(HexMap m, float hm, ObstacleGrid obs, Vector3 a, Vector3 b)
{
    float len = Vector3.Distance(a, b);
    if (len < 4) return true;
    Vector3 end = Vector3.Lerp(a, b, (len - 3) / len);
    int n = Math.Max(1, (int)MathF.Ceiling(len / 8));
    for (int k = 1; k < n; k++)
    {
        Vector3 q = Vector3.Lerp(a, end, k / (float)n);
        if (q.Y < GroundY(m, hm, q.X, q.Z)) return false;
    }
    return SegObstacle(obs, a, end) < 0;
}
