// How the AI is thinking, for evaluating its decisions in the editor. On the map: every battalion, its squads tied to the
// lead squad (which decides for all of them), a dashed arrow to the objective it chose (dotted: defending it), a solid
// arrow to where its current plan takes it, coloured by plan kind, and the node that chose the plan; each objective shows
// the best score either side gives it. Under the map, per battalion (Blue left, Red right): its goal, trigger, plan and why, what every node of
// its last response chain said, and its two best objectives with the terms of their scores.
[View] string DecisionView
{
    get
    {
        HexMap m = Map;
        if (m.N == 0 || Economy.Length < 2) return "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 20\"><text x=\"2\" y=\"14\" fill=\"#888\" font-size=\"10\">no battle yet</text></svg>";
        World wd = MakeWorld(m, Settings, Battle, AllUnits);
        const float r = 10f, w = 17.320508f;
        System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
        string F(float v) => v.ToString("0.#", inv);
        string N2(float v) => v.ToString("0.00", inv);
        string Esc(string s) => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        float X(int t) => w * (m.Col[t] + 0.5f * (m.Row[t] & 1)) + w / 2 + 2;
        float Y(int t) => 1.5f * r * m.Row[t] + r + 2;
        string Hex(int t)
        {
            (float cx, float cy) = (X(t), Y(t));
            return $"{F(cx)},{F(cy - r)} {F(cx + w / 2)},{F(cy - r / 2)} {F(cx + w / 2)},{F(cy + r / 2)} {F(cx)},{F(cy + r)} {F(cx - w / 2)},{F(cy + r / 2)} {F(cx - w / 2)},{F(cy - r / 2)}";
        }
        (float X, float Y) Pos(UnitState u)
        {
            (float x, float y) = (X(u.Tile), Y(u.Tile));
            if (u.Moving && u.NextTile >= 0 && u.NextTile < m.N) { x += (X(u.NextTile) - x) * u.Prog; y += (Y(u.NextTile) - y) * u.Prog; }
            return (x, y);
        }
        string KindColor(string k) => k switch
        {
            "assault" or "attack" or "skirmish" or "fire" or "hunt" => "#ff8a3d",
            "retreat" or "flee" or "withdraw" => "#b483ff",
            "relocate" => "#4fd1e8",
            "counterbattery" => "#ffd84a",
            "goal" or "deploy" => "#6fdc7a",
            _ => "#8a8f98",
        };
        string[] sideColor = ["#5b8def", "#e0605a"];
        string[] sideName = ["Blue", "Red"];
        float mapW = w * (m.W + 0.5f) + 4;
        float mapH = 1.5f * r * (m.H - 1) + 2 * r + 4;
        UnitState[] units = AllUnits.Where(u => u.Alive && u.Tile >= 0 && u.Tile < m.N).OrderBy(u => u.Id).ToArray();
        UnitState[] leads = units.Where(u => u.Lead == u.Id && u.Type != UnitType.Log).ToArray();
        System.Collections.Generic.Dictionary<int, ImmutableArray<GoalScore>> scores = new System.Collections.Generic.Dictionary<int, ImmutableArray<GoalScore>>();
        foreach (UnitState l in leads) scores[l.Id] = GoalScores(wd, l);

        System.Text.StringBuilder map = new System.Text.StringBuilder();
        for (int t = 0; t < m.N; t++)
        {
            bool water = m.Lake[t] || m.River[t];
            bool wood = t < Forest.Length ? Forest[t] : m.Forest[t];
            int shade = 26 + m.Elev[t] * 5;
            string fill = water ? "#22394f" : wood ? "#243a2a" : $"rgb({shade},{shade + 2},{shade + 6})";
            map.Append($"<polygon points=\"{Hex(t)}\" fill=\"{fill}\"/>");
            if (t < Owner.Length && Owner[t] is 0 or 1) map.Append($"<polygon points=\"{Hex(t)}\" fill=\"{sideColor[Owner[t]]}\" fill-opacity=\"0.10\"/>");
        }
        foreach (Objective o in m.Objs)
        {
            foreach (int t in o.Tiles) map.Append($"<polygon points=\"{Hex(t)}\" fill=\"none\" stroke=\"#d9b35c\" stroke-width=\"0.8\" stroke-opacity=\"0.6\"/>");
            if (o.Kind is ObjKind.Bridge or ObjKind.Junction) continue;
            string best = "";
            for (int f = 0; f < 2; f++)
            {
                float b = -1;
                foreach (UnitState l in leads) if (l.Side == f) foreach (GoalScore g in scores[l.Id]) if (g.Obj == o.Id) b = Math.Max(b, g.Score);
                if (b >= 0) best += $"<tspan fill=\"{sideColor[f]}\">{N2(b)} </tspan>";
            }
            map.Append($"<text x=\"{F(X(o.Center))}\" y=\"{F(Y(o.Center) - r - 2)}\" fill=\"#d9b35c\" font-size=\"7\" text-anchor=\"middle\">{o.Kind} #{o.Id}</text>");
            if (best != "") map.Append($"<text x=\"{F(X(o.Center))}\" y=\"{F(Y(o.Center) + r + 7)}\" font-size=\"6.5\" text-anchor=\"middle\">{best}</text>");
        }
        // battalions: followers tied to their lead, then goal and plan arrows, then the units on top
        foreach (UnitState u in units)
        {
            if (u.Lead < 0 || u.Lead == u.Id || u.Type == UnitType.Log) continue;
            UnitState l = units.FirstOrDefault(x => x.Id == u.Lead);
            if (l.Id == 0) continue;
            (float ax, float ay) = Pos(u);
            (float bx, float by) = Pos(l);
            map.Append($"<line x1=\"{F(ax)}\" y1=\"{F(ay)}\" x2=\"{F(bx)}\" y2=\"{F(by)}\" stroke=\"{sideColor[u.Side & 1]}\" stroke-width=\"0.8\" stroke-opacity=\"0.7\"/>");
        }
        foreach (UnitState l in leads)
        {
            (float x, float y) = Pos(l);
            if (l.GoalId >= 0 && l.GoalId < m.Objs.Length)
            {
                int c = m.Objs[l.GoalId].Center;
                string dash = l.GoalMode == "DEFEND" ? "1.5,2.5" : "5,3";
                map.Append($"<line x1=\"{F(x)}\" y1=\"{F(y)}\" x2=\"{F(X(c))}\" y2=\"{F(Y(c))}\" stroke=\"{sideColor[l.Side & 1]}\" stroke-width=\"1\" stroke-dasharray=\"{dash}\" stroke-opacity=\"0.55\" marker-end=\"url(#goal{l.Side & 1})\"/>");
            }
            if (l.P.Dest >= 0 && l.P.Dest < m.N && l.P.Dest != l.Tile)
                map.Append($"<line x1=\"{F(x)}\" y1=\"{F(y)}\" x2=\"{F(X(l.P.Dest))}\" y2=\"{F(Y(l.P.Dest))}\" stroke=\"{KindColor(l.P.Kind)}\" stroke-width=\"1.8\" marker-end=\"url(#plan)\"/>");
        }
        foreach (UnitState u in units)
        {
            (float x, float y) = Pos(u);
            string c = sideColor[u.Side & 1];
            bool lead = u.Lead == u.Id;
            float s = lead ? 1.3f : 0.9f;
            map.Append(u.Type switch
            {
                UnitType.Tank => $"<rect x=\"{F(x - 3.5f * s)}\" y=\"{F(y - 2.5f * s)}\" width=\"{F(7 * s)}\" height=\"{F(5 * s)}\" fill=\"{c}\"/>",
                UnitType.Art => $"<polygon points=\"{F(x)},{F(y - 4 * s)} {F(x + 4 * s)},{F(y + 3 * s)} {F(x - 4 * s)},{F(y + 3 * s)}\" fill=\"{c}\"/>",
                UnitType.Log => $"<rect x=\"{F(x - 2)}\" y=\"{F(y - 2)}\" width=\"4\" height=\"4\" fill=\"none\" stroke=\"{c}\" stroke-width=\"0.8\"/>",
                UnitType.Ifv or UnitType.Player => $"<circle cx=\"{F(x)}\" cy=\"{F(y)}\" r=\"2.5\" fill=\"#f2f2f2\" stroke=\"{c}\" stroke-width=\"1\"/>",
                _ => $"<circle cx=\"{F(x)}\" cy=\"{F(y)}\" r=\"{F(3 * s)}\" fill=\"{c}\"/>",
            });
            if (lead && u.Type != UnitType.Log)
            {
                map.Append($"<circle cx=\"{F(x)}\" cy=\"{F(y)}\" r=\"{F(6.5f)}\" fill=\"none\" stroke=\"{KindColor(u.P.Kind)}\" stroke-width=\"1.2\"/>");
                map.Append($"<text x=\"{F(x + 8)}\" y=\"{F(y - 3)}\" fill=\"#e6e8ec\" font-size=\"6.5\">#{u.Id} {Esc(u.P.Node)}</text>");
                map.Append($"<text x=\"{F(x + 8)}\" y=\"{F(y + 4)}\" fill=\"{KindColor(u.P.Kind)}\" font-size=\"6\">{Esc(u.P.Kind)}</text>");
            }
        }

        // the panel
        System.Text.StringBuilder panel = new System.Text.StringBuilder();
        float py = mapH + 16;
        float px = 8;
        void Line(string text, string color, float size = 8.5f, bool bold = false)
        {
            panel.Append($"<text x=\"{F(px)}\" y=\"{F(py)}\" fill=\"{color}\" font-size=\"{F(size)}\"{(bold ? " font-weight=\"bold\"" : "")}>{text}</text>");
            py += size + 3;
        }
        System.Collections.Generic.IEnumerable<string> Wrap(string s, int width)
        {
            s ??= "";
            while (s.Length > width)
            {
                int cut = s.LastIndexOf(' ', width);
                if (cut < width / 2) cut = width;
                yield return s[..cut];
                s = s[cut..].TrimStart();
            }
            if (s.Length > 0) yield return s;
        }
        Line($"AI decisions at {F(SimTime)} s  (lead squads decide; followers keep formation)", "#e6e8ec", 10, true);
        Line("plan: <tspan fill=\"#ff8a3d\">attack</tspan> <tspan fill=\"#b483ff\">withdraw</tspan> <tspan fill=\"#4fd1e8\">relocate</tspan> <tspan fill=\"#ffd84a\">counter-battery</tspan> <tspan fill=\"#6fdc7a\">objective</tspan> <tspan fill=\"#8a8f98\">wait</tspan>   goal: dashed capture, dotted defend", "#aab0ba", 8);
        py += 4;
        float top = py, bottom = py;
        for (int f = 0; f < 2; f++)
        {
            px = 8 + f * mapW / 2;
            py = top;
            Line($"{sideName[f]}: {leads.Count(l => l.Side == f)} battalions, supply {F(Economy[f].Supply)}, production {F(Economy[f].Prod)}", sideColor[f], 10, true);
            foreach (UnitState l in leads.Where(l => l.Side == f))
            {
                int squads = units.Count(u => u.Lead == l.Id && u.Type != UnitType.Log);
                float str = units.Where(u => u.Lead == l.Id && u.Type != UnitType.Log).Average(u => u.Strength);
                string goal = l.GoalId >= 0 && l.GoalId < m.Objs.Length ? $"{l.GoalMode} {m.Objs[l.GoalId].Kind} #{l.GoalId}" : "no goal";
                Line($"#{l.Id} {l.Type} battalion, {squads} squads at {F(str)}%  at {Tn(wd, l.Tile)}  goal: {goal}", "#e6e8ec", 9, true);
                Line($"trigger: {Esc(l.TrigName)}  →  node {Esc(l.P.Node)}: {Esc(l.P.Kind)} to {Tn(wd, l.P.Dest)} ({Esc(l.P.Why)})", KindColor(l.P.Kind), 8.5f);
                foreach (string s in Wrap(l.Chain, 120)) Line($"   {Esc(s)}", "#9aa1ab", 7.5f);
                foreach (GoalScore g in scores[l.Id].OrderByDescending(g => g.Score).Take(2))
                    Line($"   {(g.Obj == l.GoalId ? "▶" : " ")} {g.Mode} {m.Objs[g.Obj].Kind} #{g.Obj}: {N2(g.Score)} = {F(g.Value)} × {F(g.TypeF)} ÷ (1 + {g.Dist}/{F(Settings.DistScale)} + {N2(g.Res)}/{F(Settings.ResScale)}) × crowd {F(g.Crowd)} × stick {F(g.Stick)}",
                        g.Obj == l.GoalId ? "#d9b35c" : "#7d838c", 7.5f);
                py += 3;
            }
            bottom = Math.Max(bottom, py);
        }
        float height = bottom + 6;
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {F(mapW)} {F(height)}\" font-family=\"monospace\">");
        sb.Append("<defs>");
        sb.Append("<marker id=\"plan\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"4\" markerHeight=\"4\" orient=\"auto\"><path d=\"M0,0 L10,5 L0,10 z\" fill=\"#e6e8ec\"/></marker>");
        for (int f = 0; f < 2; f++)
            sb.Append($"<marker id=\"goal{f}\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"5\" markerHeight=\"5\" orient=\"auto\"><path d=\"M0,0 L10,5 L0,10 z\" fill=\"{sideColor[f]}\"/></marker>");
        sb.Append("</defs>");
        sb.Append($"<rect width=\"{F(mapW)}\" height=\"{F(height)}\" fill=\"#15181d\"/>");
        sb.Append(map);
        sb.Append(panel);
        sb.Append("</svg>");
        return sb.ToString();
    }
}
