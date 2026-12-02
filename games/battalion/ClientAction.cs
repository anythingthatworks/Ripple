// A one-shot request from a client: Kind says what ("mount", "dismount", "hit", "cannon"), Target which unit or body.
record ClientAction(string Kind, long Target, Vector3 Point, Vector3 Direction, float Value);
