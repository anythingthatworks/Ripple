// Something that stops rounds: a tree's trunk or crown (an upright cylinder, centre X,Z, radius R) or a building (a box,
// half sizes R east-west and HZ north-south), from height Y0 to Y1 (metres, absolute).
record Obstacle(bool Box, float X, float Z, float R, float HZ, float Y0, float Y1);
