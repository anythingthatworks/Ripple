// The host's answer, one frame later: how far the ray went before it hit something, and the enemy body it hit (-1: none).
record RayHit(RayQuery Query, float Distance, int Body, string BodyKind);
