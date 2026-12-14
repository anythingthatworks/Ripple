// What became of a round: it hit a body (Body) of unit Unit, or a player or the vehicle (Body -1); it went close by some of unit Unit (Body -2);
// or, a shell or rocket, it burst where it landed (Unit -1). At: where.
record Impact(long Seq, Round R, int Unit, int Body, Vector3 At);
