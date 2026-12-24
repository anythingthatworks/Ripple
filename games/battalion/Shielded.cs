// Whether a dome of side's (a Hitbox with Body -3) stands between a burst and a man: he is under it and the burst was on it or outside.
bool Shielded(ImmutableArray<Hitbox> boxes, int side, Vector3 burst, Vector3 man)
{
    foreach (Hitbox h in boxes)
        if (h.Body == -3 && h.Side == side && Vector3.Distance(h.To, man) < ShieldR && Vector3.Distance(h.To, burst) > ShieldR - 0.3f) return true;
    return false;
}
