// The dropship's stations with this client out of them.
CraftSeats Vacate(CraftSeats s, int client) => new(s.Pilot == client ? -1 : s.Pilot, s.GunL == client ? -1 : s.GunL, s.GunR == client ? -1 : s.GunR, s.Chin == client ? -1 : s.Chin);
