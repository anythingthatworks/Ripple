bool StepOK(World w, int a, int b) => Math.Abs(Lvl(w, b) - Lvl(w, a)) <= w.C.MaxStep;
