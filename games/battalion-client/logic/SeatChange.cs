// Getting in or out: when, and on the way out of the IFV the body is put beside the hull.
void SeatChange(Changed<int> Seat)
{
    SeatAt = Time;
    if (Seat.New == 0 && (Seat.Old == 1 || Seat.Old == 2))
    {
        float y = Body.VehicleYaw;
        ExitPlace = new Place(Time, Body.Vehicle.X + MathF.Cos(y) * 3.5f, Body.Vehicle.Z - MathF.Sin(y) * 3.5f);
    }
}
