CombatState CombatOf(UnitState u) => new CombatState
{
    Cool = u.Cool, Supp = u.Supp, Entrench = u.Entrench, Setup = u.Setup, Revealed = u.Revealed, Volleys = u.Volleys, LastFired = u.LastFired, AimUnit = u.AimUnit, AimTile = u.AimTile,
    Focus = u.Focus, Recovering = u.Recovering, DownUntil = u.DownUntil, BleedUntil = u.BleedUntil,
};
