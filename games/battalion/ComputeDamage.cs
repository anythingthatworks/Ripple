// DAMAGE = attack (soft | hard) × strength × moving × suppression × assault × splash × unseen accuracy ÷ (1 + cover + entrenchment). No random roll.
float ComputeDamage(World w, UnitState a, UnitState t, bool assault, bool splash, bool unseen)
{
    var c = w.C;
    var at = Tc(w, a.Type);
    var tt = Tc(w, t.Type);
    var ind = a.Type == UnitType.Art;
    var b = tt.Hard ? at.HardAttack : at.SoftAttack;
    var strF = 0.3f + 0.7f * a.Strength / 100;
    var moveF = !ind && Ago(w, a.LastMoveT) < 1.01f ? at.MoveFirePenalty : 1;
    var suppF = 1 - 0.5f * a.Supp;
    var assaultF = assault ? 2 : 1;
    var splashF = splash ? Tc(w, UnitType.Art).Splash : 1;
    var cover = CoverOf(w, t.Tile, ind);
    var ent = (t.Type == UnitType.Inf ? t.Entrench * tt.EntrenchProtect : 0) * (assault ? 0.5f : 1) * (ind ? c.EntrenchVsArtMult : 1);
    var accF = unseen ? Tc(w, UnitType.Art).UnseenAccuracy : 1;
    return b * strF * moveF * suppF * assaultF * splashF * accF / Math.Max(0.2f, 1 + cover + ent);
}
