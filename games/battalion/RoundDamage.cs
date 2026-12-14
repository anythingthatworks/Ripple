// What a round does to the body it hits, of 100 health (luck: 0..1, the round's own). A rifle bullet puts a man out half the time, the
// second always does, and it does nothing to armour; it takes a couple of dozen to stop a truck. A rocket or a tank shell kills a tank in one
// to two hits, and anything lighter outright. Players can take three bullets.
float RoundDamage(string kind, UnitType on, float luck) => (kind, on) switch
{
    ("rifle", UnitType.Inf) => 55 + 90 * luck,
    ("rifle", UnitType.Player) => 30 + 15 * luck,
    ("rifle", UnitType.Log) => 3 + 4 * luck,
    ("rifle", _) => 0,
    ("rocket", UnitType.Tank) => 50 + 70 * luck,
    ("rocket", UnitType.Ifv) => 40 + 40 * luck,
    (_, UnitType.Tank) => 55 + 80 * luck,
    (_, UnitType.Ifv) => 60 + 60 * luck,
    _ => 200,
};
