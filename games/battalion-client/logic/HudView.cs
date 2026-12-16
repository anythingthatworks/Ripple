// The heads-up display: status lines, the message in the middle, the crosshair's hit marker, the red damage flash, and the
// latest battle events, and the killfeed (top right).
record HudView(string Text, string Center, bool HitMark, float Flash, string Events, string Feed = "");
