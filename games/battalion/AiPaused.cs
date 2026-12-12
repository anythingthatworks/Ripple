// While true, the AI is paused: no unit sees, decides, moves, fires, captures, wears down or resupplies (the Vision to Upkeep
// phases skip). The battle clock still runs, the starting battalions still deploy, and players can still move and shoot.
// (Config.SquadsHold and Config.NoDamage only hold the squads still and make their fire harmless.)
bool AiPaused = false;
