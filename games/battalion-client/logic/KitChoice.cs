// What this player chose to carry (K cycles it at the start or while dead; --kit starts him with one): "rifle", "mg", "at", "medic", "shield" (a force field dome and a pistol), "sniper" or
// "leader". The server says what he got (Server.Me.Kit: only one may lead).
string KitChoice => KitPicked != "" ? KitPicked : Args.Kit != "" ? Args.Kit : "rifle";
