// The mouse this frame, as the host reports it: how far it moved since the last frame, its buttons, and whether the game has
// it captured (Esc frees it, a click captures it: window business the host keeps), and the wheel's notches since the last frame (up positive).
record MouseState(Vector2 Delta, bool Left, bool Right, bool Captured, float Wheel = 0);
