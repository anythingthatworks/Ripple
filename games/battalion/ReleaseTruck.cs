// A truck unit is done carrying: back to its supply work.
void ReleaseTruck(World w, int id)
{
    ref UnitState t = ref Un(w, id);
    t.P = new PlanState { Kind = "wait", Node = "", T = w.T };
    t.PathFail = false;
    PlanOver(w, ref t, "battalion moved on", "the men are off");
}
