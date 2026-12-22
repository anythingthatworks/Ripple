// A piece of a house (HouseParts): a box, its middle C and full size S; Kind 0 an outer wall, 1 an inner wall, 2 a floor or the roof, 3 the plinth,
// 4 a window sill (drawn only: rounds pass it).
record HousePart(Vector3 C, Vector3 S, int Kind);
