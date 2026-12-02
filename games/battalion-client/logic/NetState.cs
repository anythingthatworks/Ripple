// What this client reports to the server about what it controls.
[Output] ClientState NetState => Seat switch
{
    0 => new ClientState(Args.Name, Body.Player, Body.PlayerVelocity, -LookYaw, LookPitch, 0, 0),
    1 => new ClientState(Args.Name, Body.Vehicle, Body.VehicleVelocity, -DriveYaw, 0, 0, 0),
    _ => new ClientState(Args.Name, Body.Vehicle, Vector3.Zero, -Body.VehicleYaw, 0, AimYaw, AimPitch),
};
