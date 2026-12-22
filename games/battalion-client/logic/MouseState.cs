// The mouse this frame, as the host reports it: how far it moved since the last frame, its buttons, and whether the game has
// it captured (Esc frees it, a click captures it: window business the host keeps), and the wheel's notches since the last frame (up positive).
// Thumb: the forward thumb button (mouse 5); Alt: the Alt key (which the program's own keys lack), both read with the mouse.
record MouseState(Vector2 Delta, bool Left, bool Right, bool Captured, float Wheel = 0, bool Thumb = false, bool Alt = false);
