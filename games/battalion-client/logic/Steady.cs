// How a stance steadies the aim (a multiplier on drift and kick): standing 1, crouching 0.6, prone 0.3; downed, shakier.
float Steady(int stance, bool downed) => downed ? 1.4f : stance == 2 ? 0.3f : stance == 1 ? 0.6f : 1;
