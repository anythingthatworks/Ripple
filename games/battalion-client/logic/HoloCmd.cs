// The hologram map for the host to show: whether it is out, its cursor (0..1 across, 0..1 down: north to south), and whether a line is being drawn.
record HoloCmd(bool Out, Vector2 Cursor, bool Drawing);
