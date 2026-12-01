// No asteroids left, or a new game (wave 0): time for the next wave.
bool FieldClear => AsteroidSize.Count == 0 || Wave == 0;
