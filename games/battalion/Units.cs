// Every unit's components gathered into one value, for the phases.
UnitState Units(in int UnitId, in UnitType Unit, in int Side, in int Tile, in float Strength, in float Supply, in MotionState Motion,
    in PlanState Plan, in MindState Mind, in CombatState Combat, in SensesState Senses, in WoundsState Wounds, in LogiState Logi) => new UnitState
{
    Id = UnitId, Type = Unit, Side = Side, Tile = Tile, Strength = Strength, Supply = Supply,
    Alive = Strength > 0 && Combat.DownUntil < 0,
    NextTile = Motion.NextTile, Prog = Motion.Prog, Path = Motion.Path, HasPath = Motion.HasPath,
    PathDest = Motion.PathDest, RepathT = Motion.RepathT, BlockedT = Motion.BlockedT, BlockTile = Motion.BlockTile, PathFail = Motion.PathFail,
    Rerouted = Motion.Rerouted, Moving = Motion.Moving, LastMoveT = Motion.LastMoveT, StillT = Motion.StillT, HoldAdj = Motion.HoldAdj,
    DryFail = Motion.DryFail, Sidestep = Motion.Sidestep, Ride = Motion.Ride, RideT = Motion.RideT, WalkUntil = Motion.WalkUntil,
    P = Plan,
    GoalId = Mind.GoalId, GoalMode = Mind.GoalMode, Objective = Mind.Objective, MustOccupy = Mind.MustOccupy, LastDecideT = Mind.LastDecideT,
    Pending = Mind.Pending, TrigName = Mind.Trigger, Chain = Mind.Chain, Recent = Mind.Recent, Lead = Mind.Lead, Slot = Mind.Slot, Call = Mind.Call, Assaulter = Mind.Assaulter,
    Cool = Combat.Cool, Supp = Combat.Supp, Entrench = Combat.Entrench, Setup = Combat.Setup, Revealed = Combat.Revealed, Volleys = Combat.Volleys,
    LastFired = Combat.LastFired, AimUnit = Combat.AimUnit, AimTile = Combat.AimTile, Focus = Combat.Focus, Recovering = Combat.Recovering, DownUntil = Combat.DownUntil, BleedUntil = Combat.BleedUntil,
    Vis = Senses.Vis, Spot = Senses.Spot, SpotPrev = Senses.SpotPrev, SawSpotter = Senses.SawSpotter, LastContactT = Senses.LastContactT,
    LastHitT = Wounds.LastHitT, LastHitBy = Wounds.LastHitBy, LastUnseenArtT = Wounds.LastUnseenArtT, LastRelocateT = Wounds.LastRelocateT,
    AbandonTile = Wounds.AbandonTile, AbandonT = Wounds.AbandonT, Hits = Wounds.Hits, Kills = Wounds.Kills, Fit = Wounds.Fit,
    Owner = Logi.Owner, Truck = Logi.Truck, Cargo = Logi.Cargo, Delivered = Logi.Delivered,
};
