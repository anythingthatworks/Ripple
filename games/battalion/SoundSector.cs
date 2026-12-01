// Heard batteries are reported at the centre of their map sector (side 2·SoundError+1 hexes), never their exact hex.
int SoundSector(World w, int t)
{
    var err = Tc(w, UnitType.Art).SoundError;
    int g = 2 * err + 1, h = err;
    var c = Math.Min(w.M.W - 1, w.M.Col[t] / g * g + h);
    var r = Math.Min(w.M.H - 1, w.M.Row[t] / g * g + h);
    return r * w.M.W + c;
}
