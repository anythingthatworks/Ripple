// How a squad was when it fired: shared by all the rounds of its burst (a UnitState is big, and every round is kept for the history).
record FiredBy(UnitState Unit);
