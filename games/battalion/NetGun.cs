// The great gun, for clients (none outside the mission).
[Output] NetGunView NetGun => Settings.Mission && Layout.Gun >= 0
    ? new NetGunView(HexCenter(Map, Settings.HexMeters, Layout.Gun).X, HexCenter(Map, Settings.HexMeters, Layout.Gun).Y, Layout.Toward, Gun.Last, Gun.Shots, Gun.Hp)
    : new NetGunView(0, 0, 0, -100, 0, 0);
