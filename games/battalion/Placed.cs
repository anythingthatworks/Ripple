// Every soldier, tank, gun and truck where it is this tick. Rounds hit it here (Hitboxes), and clients draw it from it:
// they slide it as the server does, (Phase + 1) / 10 of the way (0 right after a tick).
[Output] Component<BodyAt> Placed;
