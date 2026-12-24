// A flak shell in flight, for clients to draw: from its gun to where it will meet the gunship (To: kept on it as it flies), how far along it is (F, 0..1)
// and how long the whole flight takes (s). It bursts at F 1.
record FlakShell(long Id, Vector3 From, Vector3 To, float F, float Flight);
