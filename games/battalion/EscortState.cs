// The escort: a friendly gunship nothing can hurt, a second Heron, which flies with the players and fires on what they lase. P, V where it is and how it
// moves (P zero: not yet out); Yaw its heading (clockwise from north); Follow the player (entity) it keeps by: the last to lase; Aim the
// spot it was told to fire on, until AimUntil; NextRound when the chin gun may fire again, Fired how many it has fired; Seen each player's last laser
// mark it has had (Seq), so only new marks set it on; NextRocket when the next rocket may go, Rockets how many it has fired; Clock its own time,
// running on smoothly between the battle's half-second steps (SimTime) so its guns can fire many rounds within one.
record EscortState(Vector3 P, Vector3 V, float Yaw, int Follow, Vector3 Aim, float AimUntil, float NextRound, int Fired, ImmutableSortedDictionary<int, int> Seen,
    float NextRocket = 0, int Rockets = 0, float Clock = 0);
