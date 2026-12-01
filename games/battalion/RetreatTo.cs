PlanState RetreatTo(World w, int dest, string reason) =>
    dest < 0 ? null : new PlanState { Kind = "retreat", Dest = dest, StopAdj = true, Safe = true, Why = $"{reason} at {Tn(w, dest)}" };
