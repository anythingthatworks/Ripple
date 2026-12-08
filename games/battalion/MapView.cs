// The battlefield as the editor draws it: terrain, who owns each hex, objectives, and every unit by side and type. A [View]
// is computed only when the editor shows it (live, or at any recorded frame), so it costs nothing while the battle runs.
[View] string MapView
{
    get
    {
        HexMap m = Map;
        if (m.N == 0) return "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 20\"><text x=\"2\" y=\"14\" fill=\"#888\" font-size=\"10\">no map yet</text></svg>";
        const float r = 10f, w = 17.320508f;
        System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
        string F(float v) => v.ToString("0.#", inv);
        float X(int t) => w * (m.Col[t] + 0.5f * (m.Row[t] & 1)) + w / 2 + 2;
        float Y(int t) => 1.5f * r * m.Row[t] + r + 2;
        string Hex(int t)
        {
            (float cx, float cy) = (X(t), Y(t));
            return $"{F(cx)},{F(cy - r)} {F(cx + w / 2)},{F(cy - r / 2)} {F(cx + w / 2)},{F(cy + r / 2)} {F(cx)},{F(cy + r)} {F(cx - w / 2)},{F(cy + r / 2)} {F(cx - w / 2)},{F(cy - r / 2)}";
        }
        string[] sideColor = ["#5b8def", "#e0605a"];
        float width = w * (m.W + 0.5f) + 4;
        float height = 1.5f * r * (m.H - 1) + 2 * r + 4;
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {F(width)} {F(height)}\" font-family=\"monospace\">");
        sb.Append($"<rect width=\"{F(width)}\" height=\"{F(height)}\" fill=\"#15181d\"/>");
        for (int t = 0; t < m.N; t++)
        {
            bool water = m.Lake[t] || m.River[t];
            bool wood = t < Forest.Length ? Forest[t] : m.Forest[t];
            int shade = 32 + m.Elev[t] * 6;
            string fill = water ? "#2b4a66" : wood ? "#2c4632" : $"rgb({shade},{shade + 3},{shade + 8})";
            sb.Append($"<polygon points=\"{Hex(t)}\" fill=\"{fill}\" stroke=\"#15181d\" stroke-width=\"0.6\"/>");
            if (t < Owner.Length && Owner[t] is 0 or 1)
                sb.Append($"<polygon points=\"{Hex(t)}\" fill=\"{sideColor[Owner[t]]}\" fill-opacity=\"0.16\"/>");
            if (m.Road[t]) sb.Append($"<circle cx=\"{F(X(t))}\" cy=\"{F(Y(t))}\" r=\"1.2\" fill=\"#8a7a5a\"/>");
        }
        foreach (Objective o in m.Objs)
        {
            foreach (int t in o.Tiles) sb.Append($"<polygon points=\"{Hex(t)}\" fill=\"none\" stroke=\"#d9b35c\" stroke-width=\"1\" stroke-opacity=\"0.7\"/>");
            sb.Append($"<text x=\"{F(X(o.Center))}\" y=\"{F(Y(o.Center) - r - 1)}\" fill=\"#d9b35c\" font-size=\"6\" text-anchor=\"middle\">{o.Kind}</text>");
        }
        foreach (UnitState u in AllUnits)
        {
            if (!u.Alive || u.Tile < 0 || u.Tile >= m.N) continue;
            (float x, float y) = (X(u.Tile), Y(u.Tile));
            if (u.Moving && u.NextTile >= 0 && u.NextTile < m.N)
            {
                x += (X(u.NextTile) - x) * u.Prog;
                y += (Y(u.NextTile) - y) * u.Prog;
            }
            string c = sideColor[u.Side & 1];
            string o = u.Strength > 0.5f ? "1" : "0.55";
            sb.Append(u.Type switch
            {
                UnitType.Tank => $"<rect x=\"{F(x - 3.5f)}\" y=\"{F(y - 2.5f)}\" width=\"7\" height=\"5\" fill=\"{c}\" fill-opacity=\"{o}\"/>",
                UnitType.Art => $"<polygon points=\"{F(x)},{F(y - 4)} {F(x + 4)},{F(y + 3)} {F(x - 4)},{F(y + 3)}\" fill=\"{c}\" fill-opacity=\"{o}\"/>",
                UnitType.Log => $"<rect x=\"{F(x - 2)}\" y=\"{F(y - 2)}\" width=\"4\" height=\"4\" fill=\"none\" stroke=\"{c}\" stroke-width=\"1\"/>",
                UnitType.Ifv => $"<rect x=\"{F(x - 4)}\" y=\"{F(y - 3)}\" width=\"8\" height=\"6\" rx=\"2\" fill=\"#f2f2f2\" stroke=\"{c}\" stroke-width=\"1.2\"/>",
                UnitType.Player => $"<circle cx=\"{F(x)}\" cy=\"{F(y)}\" r=\"2.5\" fill=\"#f2f2f2\" stroke=\"{c}\" stroke-width=\"1\"/>",
                _ => $"<circle cx=\"{F(x)}\" cy=\"{F(y)}\" r=\"3\" fill=\"{c}\" fill-opacity=\"{o}\"/>",
            });
            sb.Append($"<text x=\"{F(x)}\" y=\"{F(y + 8)}\" fill=\"#c8ccd4\" font-size=\"4.5\" text-anchor=\"middle\">#{u.Id}</text>");
        }
        sb.Append("</svg>");
        return sb.ToString();
    }
}
