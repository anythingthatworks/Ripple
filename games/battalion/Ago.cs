// Elapsed WORLD seconds since t (scaled by Pace): every "recently / remembered for N s" window uses this.
float Ago(World w, float t) => (w.T - t) * w.C.Pace;
