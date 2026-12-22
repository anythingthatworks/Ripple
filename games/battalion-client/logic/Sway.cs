// Where the gun points off the middle of the view (radians: X right, Y up): the crosshair drifts and bounces with breathing, walking,
// running and jumping, and kicks with each shot; the rounds go where it is, and the gun in his hands follows it. The view itself stays put.
Vector2 Sway = Vector2.Zero;
