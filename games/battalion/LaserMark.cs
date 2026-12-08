// A laser rangefinder mark a player made: Seq counts that player's marks (clients redraw when it changes); the beam ran from
// From to To, Distance metres. Seq 0 means none yet.
record LaserMark(int Seq, Vector3 From, Vector3 To, float Distance);
