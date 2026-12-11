// A side's tally: kills, losses and captures. Deployed: its starting battalions are on the front line.
record SideStats
{
    public int Kills { get; init; }
    public int Losses { get; init; }
    public int Caps { get; init; }
    public bool Deployed { get; init; }
}
