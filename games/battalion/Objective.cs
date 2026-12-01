// Something worth taking: a city cluster, factory, oil field, bridge cluster, road junction or entry road. Home: the side whose entry road it is, else -1.
record Objective(int Id, ObjKind Kind, ImmutableArray<int> Tiles, int Center, int Home);
