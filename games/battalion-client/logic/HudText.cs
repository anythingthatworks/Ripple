string HudText
{
    get
    {
        ServerView s = Server;
        VehicleInfo v = s.Vehicle;
        CraftInfo k = s.Craft;
        string seat = Seat switch
        {
            0 => "on foot",
            1 => "DRIVING",
            2 => "GUNNER",
            3 => $"PILOT   {Body.CraftAgl:0} m up   {new Vector2(Body.CraftVelocity.X, Body.CraftVelocity.Z).Length() * 3.6f:0} km/h   CHIN {k.Chin}   ROCKETS {k.Rockets}   FLARES {k.Flares}   HULL {k.Hp:0}%" +
                 (SnapTo is not null ? $"   GUNS ON {SnapTo.Name}'s LASE" : Server.Lases.Length > 0 ? $"   {Server.Lases.Length} lasing" : ""),
            4 => "LEFT DOOR GUN",
            5 => "RIGHT DOOR GUN",
            6 => "ABOARD",
            _ => "SEATED",
        };
        bool near = Seat == 0 && v.Exists && Vector3.Distance(Body.Player, Body.Vehicle) < 8;
        bool nearCraft = Seat == 0 && k.Exists && Vector3.Distance(Body.Player, Body.Craft) < 12;
        string station = Seat == 6 && InCraft ? StationNear(Body.Aboard, k, s.MyId).Seat switch
        {
            3 => "   [E] fly",
            4 or 5 => "   [E] door gun",
            7 => "   [E] sit",
            _ => "",
        } : "";
        string won = s.Winner < 0 ? "" : s.Winner == 0 ? "BLUE WINS" : "RED WINS";
        string ifv = !v.Exists ? "" : v.Down ? "   IFV DESTROYED (back soon)" : $"   IFV {MathF.Max(0, v.Health):0}%";
        bool hands = Walking;
        string kit = s.Me.Kit;
        string tools = Downed ? "   DOWNED: rifle only" : HoloOut ? "   [4 MAP] mouse moves the cursor, click pings, hold right draws, X wipes"
            : "   " + ToolTag(Tool, 1, kit == "mg" ? "MG" : "RIFLE") + "  " + ToolTag(Tool, 2, "DESIGNATOR") + (kit == "at" ? "  " + ToolTag(Tool, 3, "LAUNCHER " + AtRockets) : "") +
              "  " + ToolTag(Tool, 4, "MAP") + (Tool == 2 ? "   click ping, hold right lase" : "");
        Mate hurt = NearDowned;
        string care = hurt is null ? Dragging is not null ? $"   dragging {Dragging.Name}: G lets go" : ""
            : kit == "medic" ? $"   [hold E] get {hurt.Name} up   [G] drag" : $"   [G] drag {hurt.Name}";
        string kitLine = KitName(kit) + (KitChoice != kit ? " (wanted " + KitName(KitChoice) + ")" : "") + "   K kit";
        return $"BATTALION   battle time {s.SimTime:0}s   {won}\n{SideLine(s.Sides, 0, "Blue")}\n{SideLine(s.Sides, 1, "Red")}\n" +
               $"health {s.Me.Health:0}   {seat}{(hands ? tools : "")}{ifv}" +
               $"{(near ? "   [E] mount" : nearCraft ? "   [E] board the dropship" : "")}{station}{care}\n{kitLine}\n" +
               $"{(s.Connected ? "connected" : "connecting...")}   Tab overview   Esc mouse{(Args.Bot != "" ? $"   bot: {Args.Bot}" : "")}";
    }
}
