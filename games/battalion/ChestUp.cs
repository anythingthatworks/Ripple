// How high a player's chest is above his feet (m): standing, crouching (1) or lying prone (2).
float ChestUp(int stance) => stance == 2 ? 0.3f : stance == 1 ? 0.8f : 1.2f;
