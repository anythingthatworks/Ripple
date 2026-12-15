// The nearest downed squad mate within reach (3 m) of this player on foot (null: none).
Mate NearDowned => Seat != 0 || Downed ? null : Server.Mates.Where(m => m.Client != Server.MyId && m.Bleed >= 0 && !m.Down && m.Seat == 0 && Vector3.Distance(m.Position, Body.Player) < 3)
    .OrderBy(m => Vector3.Distance(m.Position, Body.Player)).FirstOrDefault();
