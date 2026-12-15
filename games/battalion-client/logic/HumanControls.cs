// The keyboard and mouse as controls: WASD, Shift sprints, Space jumps (or brakes, or climbs), Ctrl or C descends, E mounts,
// Tab toggles the overview, the left button fires (not the click that captured the mouse), the right button zooms, 1 and 2
// pick the rifle or designator, F pops a flare.
Controls HumanControls => new(
    new Vector2((KeyD ? 1 : 0) - (KeyA ? 1 : 0), (KeyW ? 1 : 0) - (KeyS ? 1 : 0)), KeyLeftShift, KeySpace, KeySpace,
    Mouse.Captured && Mouse.Left && Time - CapturedAt > 0.3f, Mouse.Captured && Mouse.Right, KeyE, KeyTab,
    Mouse.Captured ? Mouse.Delta : Vector2.Zero, false, 0, 0, KeyOne ? 1 : KeyTwo ? 2 : 0,
    (KeySpace ? 1 : 0) - (KeyLeftControl || KeyC ? 1 : 0), KeyF);
