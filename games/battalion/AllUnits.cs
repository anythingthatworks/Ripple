// Every unit as one value each, sorted by id: what the phases work on. A player inside the IFV is not on the battlefield
// (the AI sees, shoots and fights the vehicle, not its crew), so mounted players are left out until they get out.
ImmutableArray<UnitState> AllUnits
{
    get
    {
        ImmutableArray<UnitState>.Builder all = ImmutableArray.CreateBuilder<UnitState>();
        foreach ((Entity e, UnitState u) in Units)
        {
            if (Pose.Has(e) && Pose[e].Seat > 0) continue;
            all.Add(u);
        }
        return all.OrderBy(u => u.Id).ToImmutableArray();
    }
}
