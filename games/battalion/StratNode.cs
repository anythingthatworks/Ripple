// A point of the strategy layer. Tier 1: a point worth fighting over (Kind town, factory, oil, bridge or crossroads; Size:
// how many hexes it covers; Obj: the objective it is, else -1). Tier 2 (Kind "fire"): a position to shoot at the tier-1
// point Target from. Tier 3 (Kind "staging"): a position to attack the tier-2 position Target from. Tier 0 (Kind "supply"):
// an entry road, where Side's supply comes from. Height: ground height (m); Above: how far it stands above its Target (m);
// Cover: what a position has ("forest edge", "high ground", "forest" or "open"). SupplyPath and SupplyCost, one per side:
// the hexes of the cheapest truck route back to that side's supply (empty where none) and its effort (-1 where none).
// Lean: the side whose supply is easier to reach, the side it starts on (-1: neither).
record StratNode(int Id, string Kind, int Tier, int Tile, int Size, float Height, int Obj, int Side, int Target, float Above,
    string Cover, ImmutableArray<ImmutableArray<int>> SupplyPath = default, ImmutableArray<float> SupplyCost = default, int Lean = -1);
