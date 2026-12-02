// A one-shot request for the server (the server's ClientAction).
record ClientAction(string Kind, long Target, Vector3 Point, Vector3 Direction, float Value);
