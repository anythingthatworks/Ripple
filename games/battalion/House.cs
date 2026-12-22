// A town house: its middle (X, Z), its width east-west W and depth north-south D (metres), its storeys (1 or 2), the side its front door is on (Front: 0
// north, 1 east, 2 south, 3 west), the height of its ground floor (Floor) and of the lowest ground under it (Base: the plinth it stands on goes down to
// there), and Seed for the rest of its details (HouseParts).
record House(float X, float Z, float W, float D, int Floors, int Front, float Floor, float Base, int Seed);
