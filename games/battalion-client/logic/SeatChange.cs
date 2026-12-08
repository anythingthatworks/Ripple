// Getting in or out: a note on the controls, and on the way out the body is put beside the hull.
void SeatChange(Changed<int> Seat)
{
    SeatNote = new Note(Seat.New switch
    {
        0 => "on foot",
        1 => "driving: W/S throttle, A/D steer, Space brake, E to get out",
        _ => "gunner: mouse aims, LMB fires the 25 mm, RMB zooms, E to get out",
    }, Time);
    if (Seat.New == 0 && Seat.Old != 0)
    {
        float y = Body.VehicleYaw;
        ExitPlace = new Place(Time, Body.Vehicle.X + MathF.Cos(y) * 3.5f, Body.Vehicle.Z - MathF.Sin(y) * 3.5f);
    }
}
