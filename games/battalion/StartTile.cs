// Where the players start: two hexes in front of Blue's middle entry road, on dry ground.
int StartTile(HexMap m)
{
    var e = m.Entries[0][m.Entries[0].Length / 2];
    var best = e;
    foreach (var t in InRadius(m, e, 2))
    {
        if (m.River[t] && !m.Bridge[t]) continue;
        if (m.Row[t] < m.Row[best] || (m.Row[t] == m.Row[best] && Math.Abs(m.Col[t] - m.Col[e]) < Math.Abs(m.Col[best] - m.Col[e]))) best = t;
    }
    return best;
}
