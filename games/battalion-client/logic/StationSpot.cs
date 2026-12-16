// Where the body is held at a station aboard the dropship (its frame; the floor is 0.6 m up): the cockpit (3) and the left
// and right door guns (4, 5), the chin gunner beside the pilot (8).
Vector3 StationSpot(int seat) => seat switch
{
    3 => new Vector3(0, 0.6f, -5.4f),
    4 => new Vector3(-1.75f, 0.6f, -1.9f),
    5 => new Vector3(1.75f, 0.6f, -1.9f),
    8 => new Vector3(0.95f, 0.6f, -5.4f),
    _ => Vector3.Zero,
};
