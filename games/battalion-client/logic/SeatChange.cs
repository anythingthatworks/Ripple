// Getting in or out: a note on the controls, and on the way out of the IFV the body is put beside the hull.
void SeatChange(Changed<int> Seat)
{
    SeatNote = new Note(Seat.New switch
    {
        0 => "on foot",
        1 => "driving: W/S throttle, A/D steer, Space brake, E to get out",
        2 => "gunner: mouse aims, LMB fires the 25 mm, RMB zooms, E to get out",
        3 => "pilot: mouse turns, W/S forward/back, A/D strafe, Space climbs, Ctrl or C descends, Shift dashes, E leaves the seat",
        4 or 5 => "door gun: mouse aims, LMB fires, RMB zooms, E leaves the gun",
        6 => "aboard: walk to the cockpit, a door gun or a bench and press E; step out of a door to jump",
        _ => "seated: look around, E stands up",
    }, Time);
    SeatAt = Time;
    if (Seat.New == 0 && (Seat.Old == 1 || Seat.Old == 2))
    {
        float y = Body.VehicleYaw;
        ExitPlace = new Place(Time, Body.Vehicle.X + MathF.Cos(y) * 3.5f, Body.Vehicle.Z - MathF.Sin(y) * 3.5f);
    }
}
