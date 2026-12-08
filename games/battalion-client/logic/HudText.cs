string HudText
{
    get
    {
        ServerView s = Server;
        VehicleInfo v = s.Vehicle;
        string seat = Seat == 0 ? "on foot" : Seat == 1 ? "DRIVING" : "GUNNER";
        bool near = Seat == 0 && v.Exists && Vector3.Distance(Body.Player, Body.Vehicle) < 8;
        string won = s.Winner < 0 ? "" : s.Winner == 0 ? "BLUE WINS" : "RED WINS";
        string ifv = !v.Exists ? "" : v.Down ? "   IFV DESTROYED (back soon)" : $"   IFV {MathF.Max(0, v.Health):0}%";
        return $"BATTALION   battle time {s.SimTime:0}s   {won}\n{SideLine(s.Sides, 0, "Blue")}\n{SideLine(s.Sides, 1, "Red")}\n" +
               $"health {s.Me.Health:0}   {seat}{(Seat == 0 ? (Tool == 1 ? "   [1 RIFLE]  2 rangefinder" : "   1 rifle  [2 RANGEFINDER]") : "")}{ifv}{(near ? "   [E] mount" : "")}\n" +
               $"{(s.Connected ? "connected" : "connecting...")}   Tab overview   Esc mouse{(Args.Bot != "" ? $"   bot: {Args.Bot}" : "")}";
    }
}
