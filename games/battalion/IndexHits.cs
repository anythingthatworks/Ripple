// f: how far into the tick the bodies are.
HitIndex IndexHits(ImmutableArray<Hitbox> boxes, float f)
{
    HitIndex ix = new HitIndex(new System.Collections.Generic.Dictionary<int, Hitbox>(), new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Hitbox>>(),
        new System.Collections.Generic.Dictionary<(int X, int Z), System.Collections.Generic.List<(Hitbox Box, Vector3 P)>>());
    foreach (Hitbox h in boxes)
    {
        if (h.Body >= 0) ix.ByBody[h.Body] = h;
        if (h.Body != -3 && !ix.ByUnit.TryGetValue(h.Unit, out System.Collections.Generic.List<Hitbox> unit)) ix.ByUnit[h.Unit] = unit = new System.Collections.Generic.List<Hitbox>();
        if (h.Body != -3) ix.ByUnit[h.Unit].Add(h); // a shield (-3) is not his body: only rounds meet it (Cells)
        Vector3 p = Vector3.Lerp(h.From, h.To, f);
        (int X, int Z) cell = ((int)MathF.Floor(p.X / 100), (int)MathF.Floor(p.Z / 100));
        if (!ix.Cells.TryGetValue(cell, out System.Collections.Generic.List<(Hitbox Box, Vector3 P)> near)) ix.Cells[cell] = near = new System.Collections.Generic.List<(Hitbox Box, Vector3 P)>();
        near.Add((h, p));
    }
    return ix;
}
