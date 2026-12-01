// Phase 9: every body takes its place in its platoon's formation. A platoon fields ceil(strength × bodies) of them; the most
// damaged bodies (players' hits) fall first.
void BodiesTick(bool BodiesNow)
{
    if (!BodiesNow || Map.N == 0 || Economy.Length < 2) return;
    var c = Settings;
    var hm = c.HexMeters;
    var byPlatoon = ImmutableSortedDictionary.CreateBuilder<int, ImmutableArray<(Entity B, BodyInfo I)>>();
    foreach (var (b, info) in Body)
        byPlatoon[info.Platoon] = (byPlatoon.TryGetValue(info.Platoon, out var l) ? l : ImmutableArray<(Entity, BodyInfo)>.Empty).Add((b, info));
    foreach (var (e, u) in Units)
    {
        if (IsPlayerT(u.Type)) continue;
        var known = Contacts.Length > u.Side ? Contacts[u.Side] : ImmutableSortedDictionary<int, Contact>.Empty;
        var pos = UnitPos(Map, hm, u);
        var yaw = Heading(Map, hm, u, known);
        NetUnit[e] = new NetUnitView(u.Type, u.Side, pos.X, pos.Y, u.Strength, u.Supply, u.P.Kind, u.P.Node, u.P.Why, u.TrigName);
        if (!byPlatoon.TryGetValue(u.Id, out var bodies)) continue;
        var tc = c.Types[(int)u.Type];
        var n = bodies.Length;
        var alive = u.Strength <= 0 ? 0 : Math.Clamp((int)MathF.Ceiling(u.Strength / 100 * n - 0.001f), 1, n);
        var dead = bodies.OrderBy(x => x.I.Hp).ThenByDescending(x => x.I.Slot).Take(n - alive).Select(x => x.B.Id).ToImmutableHashSet();
        var perRow = u.Type == UnitType.Inf ? 3 : 2;
        var pose = u.Moving ? 1 : u.Entrench >= 0.5f ? 2 : SimTime - u.LastFired < 3 ? 3 : 0;
        float sin = MathF.Sin(yaw), cos = MathF.Cos(yaw);
        var k = 0;
        foreach (var (b, info) in bodies.OrderBy(x => x.I.Slot))
        {
            var isDead = dead.Contains(b.Id);
            var idx = isDead ? info.Slot : k++;
            var row = idx / perRow;
            var col = idx % perRow - (perRow - 1) / 2f;
            var sp = tc.BodySpacing;
            var right = (col + Jitter(b.Id, 1) * 0.5f) * sp;
            var back = (row + Jitter(b.Id, 2) * 0.5f) * sp;
            // right = (cos, sin), back = (-sin, cos) for yaw measured clockwise from north (-z)
            var x = pos.X + right * cos - back * sin;
            var z = pos.Y + right * sin + back * cos;
            NetBody[b] = new NetBodyView(u.Type, u.Side, x, z, yaw, !isDead, u.Id, pose);
        }
    }
}
