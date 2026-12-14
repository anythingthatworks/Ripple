// What a burst d metres away does to a body, of 100 health. Splinters hit a man or miss him: the chance (against luck, 0..1) falls with distance, and the
// lower he is and the deeper dug in (dug, 0..1) the smaller it is. A 155 mm shell (art) catches most men standing within 20 m, and few lying
// beyond 10; a tank shell or rocket only those next to it. Vehicles suffer only close bursts, tanks next to nothing but a direct hit.
float BlastDamage(bool art, UnitType on, int stance, float dug, float d, float luck)
{
    if (on is UnitType.Inf or UnitType.Player)
    {
        float r = (art, stance) switch { (true, 0) => 24, (true, 1) => 17, (true, _) => 11, (_, 0) => 6, (_, 1) => 5, _ => 3.5f };
        r *= 1 - 0.6f * dug;
        float p = MathF.Exp(-(d / r) * (d / r));
        return luck < p ? (on == UnitType.Player ? 45 : 60) + 80 * (1 - luck / p) : 0;
    }
    if (!art) return 0;
    return on switch
    {
        UnitType.Tank => d < 3.5f ? 60 + 60 * luck : d < 10 ? 10 * luck : 0,
        UnitType.Log => d < 8 ? 150 : d < 25 ? 60 * luck : 0,
        _ => d < 4 ? 150 : d < 14 ? 35 * luck : 0,
    };
}
