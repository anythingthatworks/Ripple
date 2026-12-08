// Control of an objective from side f's view, by ownership of its hexes.
string ObjControl(World w, int f, Objective o)
{
    int ours = 0, en = 0;
    foreach (int t in o.Tiles) { if (w.Owner[t] == f) ours++; else if (w.Owner[t] == 1 - f) en++; }
    return ours == o.Tiles.Length ? "ours" : en > 0 ? "enemy" : ours > 0 ? "contested" : "neutral";
}
