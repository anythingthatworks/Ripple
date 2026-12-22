// Something that stops rounds: a tree's trunk or crown (an upright cylinder, centre X,Z, radius R) or a building (a box,
// half sizes R along its own X and HZ along its own Z), from height Y0 to Y1 (metres, absolute). A box may be turned: its X axis is (Cos, Sin)
// on the ground (x east, z south), its Z axis (-Sin, Cos); ObsLocal and ObsWorld go between the ground and the box's own frame.
record Obstacle(bool Box, float X, float Z, float R, float HZ, float Y0, float Y1, float Cos = 1, float Sin = 0);
