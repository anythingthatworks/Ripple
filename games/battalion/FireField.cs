// What the fire phase knows of the bodies on the field: their hit boxes, the health of each (Hp, by body, taken down as they are hit),
// what stands in the way of splinters (Obs), and the men riding each truck unit (Riders, by the truck's unit).
record FireField(ImmutableArray<Hitbox> Boxes, System.Collections.Generic.Dictionary<int, float> Hp, ObstacleGrid Obs,
    System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<(int Unit, int Body)>> Riders);
