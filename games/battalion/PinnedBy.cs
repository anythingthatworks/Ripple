// Whether side f's fire hit unit id within PinWindow (pinned: suppressed, fires back weaker).
bool PinnedBy(World w, int f, int id) => w.F[f].Pin.TryGetValue(id, out float t) && Ago(w, t) < w.C.PinWindow;
