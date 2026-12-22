// The keyboard and mouse as controls: WASD, Shift sprints, Space jumps (or brakes, or climbs), Ctrl or C descends, E mounts,
// Tab toggles the overview, the left button fires (not the click that captured the mouse), the right button zooms, 1 to 4
// pick the rifle, designator, rocket launcher (anti-tank) or hologram map, F pops a flare, K the next kit, G drags, X wipes the map, the wheel zooms it, R reloads,
// Ctrl or mouse 5 crouches, Alt goes prone (diving on the move).
Controls HumanControls => new(
    new Vector2((KeyD ? 1 : 0) - (KeyA ? 1 : 0), (KeyW ? 1 : 0) - (KeyS ? 1 : 0)), KeyLeftShift, KeySpace, KeySpace,
    Mouse.Captured && Mouse.Left && Time - CapturedAt > 0.3f, Mouse.Captured && Mouse.Right, KeyE, KeyTab,
    Mouse.Captured ? Mouse.Delta : Vector2.Zero, false, 0, 0, KeyOne ? 1 : KeyTwo ? 2 : KeyThree ? 3 : KeyFour ? 4 : 0,
    (KeySpace ? 1 : 0) - (KeyLeftControl || KeyC ? 1 : 0), KeyF, KeyK, KeyG, KeyX, Mouse.Captured ? Mouse.Wheel : 0, KeyR, KeyLeftControl || Mouse.Thumb, Mouse.Alt);
