// The hologram map for the host to show: whether it is out, its cursor (0..1 across, 0..1 down: north to south), whether a line is being drawn,
// and the part of the battlefield shown: its middle (as the cursor) and the zoom (1 the whole map, 8 an eighth of it across).
record HoloCmd(bool Out, Vector2 Cursor, bool Drawing, Vector2 Center = default, float Zoom = 1);
