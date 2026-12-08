// DAMAGE = attack (soft | hard) × strength × moving × suppression × assault × splash × unseen accuracy ÷ (1 + cover + entrenchment). No random roll.
float ComputeDamage(World w, UnitState a, UnitState t, bool assault, bool splash, bool unseen)
{
    Config c = w.C;
    TypeCfg at = Tc(w, a.Type);
    TypeCfg tt = Tc(w, t.Type);
    bool ind = a.Type == UnitType.Art;
    float b = tt.Hard ? at.HardAttack : at.SoftAttack;
    float strF = 0.3f + 0.7f * a.Strength / 100;
    float moveF = !ind && Ago(w, a.LastMoveT) < 1.01f ? at.MoveFirePenalty : 1;
    float suppF = 1 - 0.5f * a.Supp;
    int assaultF = assault ? 2 : 1;
    float splashF = splash ? Tc(w, UnitType.Art).Splash : 1;
    float cover = CoverOf(w, t.Tile, ind);
    float ent = (t.Type == UnitType.Inf ? t.Entrench * tt.EntrenchProtect : 0) * (assault ? 0.5f : 1) * (ind ? c.EntrenchVsArtMult : 1);
    float accF = unseen ? Tc(w, UnitType.Art).UnseenAccuracy : 1;
    return b * strF * moveF * suppF * assaultF * splashF * accF / Math.Max(0.2f, 1 + cover + ent);
}
