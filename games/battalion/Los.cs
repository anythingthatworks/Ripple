// Line of sight: hills block when the ground rises above the sight line; forests cannot be seen through.
bool Los(HexMap m, bool[] forest, float eyeHeight, int a, int b)
{
    if (a == b) return true;
    var line = HexLine(m, a, b);
    var n = line.Length - 1;
    var ha = m.Elev[a] + eyeHeight;
    var hb = m.Elev[b] + eyeHeight;
    for (var i = 1; i < n; i++)
    {
        var t = line[i];
        if (t < 0) continue;
        if (forest[t]) return false;
        if (m.Elev[t] > ha + (hb - ha) * i / n) return false;
    }
    return true;
}
