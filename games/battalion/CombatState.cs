// Fighting state: weapon cooldown, suppression, entrenchment (infantry), artillery setup, revealed by firing, volleys fired
// from this hex, when it last fired and at what (AimUnit, or for artillery the hex AimTile: turrets track it), the player focus target, and whether it is recovering strength right now.
record CombatState
{
    public float Cool { get; init; }
    public float Supp { get; init; }
    public float Entrench { get; init; }
    public float Setup { get; init; }
    public bool Revealed { get; init; }
    public int Volleys { get; init; }
    public float LastFired { get; init; } = -99;
    public int AimUnit { get; init; } = -1;
    public int AimTile { get; init; } = -1;
    public int Focus { get; init; } = -1;
    public bool Recovering { get; init; }
    // A downed player or vehicle comes back at this time (-1: not down).
    public float DownUntil { get; init; } = -1;
    // A downed player (in the mission) bleeds out at this time unless a medic gets him up (-1: not downed).
    public float BleedUntil { get; init; } = -1;
}
