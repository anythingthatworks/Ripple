// v2/v3 objective choice: the objective with the best score (GoalScores), to CAPTURE or DEFEND.
void PickGoal(World w, ref UnitState u)
{
    int bestId = -1; string bestMode = ""; float bs = float.NegativeInfinity;
    foreach (GoalScore g in GoalScores(w, u))
        if (g.Score > bs) { bs = g.Score; bestId = g.Obj; bestMode = g.Mode; }
    if (bestId >= 0 && (u.GoalId != bestId || u.GoalMode != bestMode))
        LogEvent(w, $"{SideName(u.Side)} #{u.Id} {u.Type} chose {bestMode} {w.M.Objs[bestId].Kind} {Tn(w, w.M.Objs[bestId].Center)} (score {bs:0.00})");
    u.GoalId = bestId;
    u.GoalMode = bestMode;
}
