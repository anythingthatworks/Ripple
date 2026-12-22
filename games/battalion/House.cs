// A town house: its middle (X, Z), its width W along the street it faces and depth D back from it (metres), its storeys (1 or 2), which way it
// is turned (its own X axis (Cos, Sin) on the ground, along the street; its own -Z, its front with the door, toward the street), the height of
// its ground floor (Floor) and of the lowest ground under it (Base: the plinth it stands on goes down to there), and Seed for the rest of its
// details (HouseParts).
record House(float X, float Z, float W, float D, int Floors, float Cos, float Sin, float Floor, float Base, int Seed);
