// A side's tally: kills, losses and captures. Battalions: how many it has fielded (each is numbered). Deployed: its starting battalions are on the front line.
record SideStats
{
    public int Kills { get; init; }
    public int Losses { get; init; }
    public int Caps { get; init; }
    public int Battalions { get; init; }
    public bool Deployed { get; init; }
}
