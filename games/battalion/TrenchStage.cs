// The stage a trench has reached when its squad is dug in this far (UnitState.Entrench, 0..1; a minute and more of digging each).
int TrenchStage(float entrench) => entrench >= 0.95f ? 3 : entrench >= 0.6f ? 2 : entrench >= 0.25f ? 1 : 0;
