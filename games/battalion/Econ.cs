// A side's economy: supply stockpile, production points, the spawn cycle over entry roads, kills, losses and captures. Deployed: its starting battalions are on the front line.
record Econ
{
    public float Supply { get; init; }
    public float Prod { get; init; }
    public int SpawnK { get; init; }
    public int Kills { get; init; }
    public int Losses { get; init; }
    public UnitType NextType { get; init; }
    public float SupplyRate { get; init; }
    public float ProdRate { get; init; }
    public int Oil { get; init; }
    public int Facts { get; init; }
    public float OverrunLost { get; init; }
    public int Caps { get; init; }
    public bool Deployed { get; init; }
}
