string HudText
{
    get
    {
        var s = Server;
        var v = s.Vehicle;
        var seat = Seat == 0 ? "on foot" : Seat == 1 ? "DRIVING" : "GUNNER";
        var near = Seat == 0 && v.Exists && Vector3.Distance(Body.Player, Body.Vehicle) < 8;
        var won = s.Winner < 0 ? "" : s.Winner == 0 ? "BLUE WINS" : "RED WINS";
        var ifv = !v.Exists ? "" : v.Down ? "   IFV DESTROYED (back soon)" : $"   IFV {MathF.Max(0, v.Health):0}%";
        return $"BATTALION   battle time {s.SimTime:0}s   {won}\n{SideLine(s.Sides, 0, "Blue")}\n{SideLine(s.Sides, 1, "Red")}\n" +
               $"health {s.Me.Health:0}   {seat}{ifv}{(near ? "   [E] mount" : "")}\n" +
               $"{(s.Connected ? "connected" : "connecting...")}   Tab overview   Esc mouse{(Args.Bot != "" ? $"   bot: {Args.Bot}" : "")}";
    }
}
