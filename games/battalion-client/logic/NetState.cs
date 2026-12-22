// What this client reports to the server about what it controls.
[Output] ClientState NetState => (Seat switch
{
    0 => new ClientState(Args.Name, Body.Player, Body.PlayerVelocity, -LookYaw, LookPitch, 0, 0, 0),
    1 => new ClientState(Args.Name, Body.Vehicle, Body.VehicleVelocity, -DriveYaw, 0, 0, 0, 0),
    2 => new ClientState(Args.Name, Body.Vehicle, Vector3.Zero, -Body.VehicleYaw, 0, AimYaw, AimPitch, 0),
    3 => new ClientState(Args.Name, Body.Craft, Body.CraftVelocity, Body.CraftYaw, Body.CraftPitch, 0, 0, Body.CraftRoll),
    4 or 5 or 8 => new ClientState(Args.Name, Body.Aboard, Vector3.Zero, -LookYaw, LookPitch, GunYaw, GunPitch, 0),
    _ => InCraft ? new ClientState(Args.Name, Body.Aboard, Body.PlayerVelocity, -LookYaw, LookPitch, 0, 0, 0)
                 : new ClientState(Args.Name, Body.Player, Body.PlayerVelocity, -LookYaw, LookPitch, 0, 0, 0),
}) with { Kit = KitChoice, Stance = Seat == 0 ? Stance : 0 };
