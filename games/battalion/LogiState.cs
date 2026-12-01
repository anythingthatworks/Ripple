// Supply: a truck's platoon (Owner) and cargo; a platoon's truck. Entity ids, -1 for none.
record LogiState
{
    public int Owner { get; init; } = -1;
    public int Truck { get; init; } = -1;
    public float Cargo { get; init; }
    public float Delivered { get; init; }
}
