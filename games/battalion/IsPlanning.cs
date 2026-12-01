// Planning triggers choose a new objective and run the planning chain.
bool IsPlanning(string trig) => trig is "objective complete" or "orders released" or "spawned";
