// Planning triggers: the unit's plan is over (or it has none), so it chooses its objective again and runs the planning chain.
bool IsPlanning(string trig) => trig is "spawned" or "orders released" or "arrived" or "hold over" or "recovered" or "resupplied"
    or "target lost" or "out of range" or "objective taken" or "no path" or "squad lost" or "delivered" or "loaded" or "squad needs supply" or "battalion moved on";
