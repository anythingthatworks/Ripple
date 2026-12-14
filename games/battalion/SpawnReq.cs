// A unit a phase wants created: its type, side, hex, and (for a supply truck) the battalion it serves, by request index.
// Lead: the request of its battalion's lead squad (-1: it leads, or is not in a battalion); Slot: its place in the battalion;
// Dug: it starts dug in; Orders: the plan it starts with; Call, Assaulter: see MindState; ForUnit: for a truck, the lead squad already
// in the battle it serves (-1: ForRequest's). Ride: the platoon starts on its trucks.
record SpawnReq(UnitType Type, int Side, int Tile, int ForRequest, int Lead = -1, int Slot = 0, bool Dug = false, PlanState? Orders = null,
    string Call = "", bool Assaulter = false, int ForUnit = -1, bool Ride = false);
