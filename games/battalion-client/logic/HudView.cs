// The heads-up display: status lines, the message in the middle, the crosshair's hit marker, the red damage flash, and the
// latest battle events, and the killfeed (top right). Cross: where the crosshair is (the point the gun points at; zero: the middle of the view).
record HudView(string Text, string Center, bool HitMark, float Flash, string Events, string Feed = "", Vector3 Cross = default);
