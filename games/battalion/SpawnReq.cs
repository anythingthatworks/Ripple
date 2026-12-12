// A unit a phase wants created: its type, side, hex, and (for a supply truck) the battalion it serves, by request index.
// Lead: the request of its battalion's lead squad (-1: it leads, or is not in a battalion); Slot: its place in the battalion;
// Dug: it starts dug in; Orders: the plan it starts with.
record SpawnReq(UnitType Type, int Side, int Tile, int ForRequest, int Lead = -1, int Slot = 0, bool Dug = false, PlanState? Orders = null);
