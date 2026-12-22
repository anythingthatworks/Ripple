// One of the escort's rounds (for clients to draw flying): when it was fired, from where to where it strikes, whether it is a rocket (160 m/s)
// or a chin gun round (300 m/s), and when it gets there (Arrive): what it does is settled then (EscortStep), Done once it is.
record EscortShot(float T, Vector3 From, Vector3 To, bool Rocket, float Arrive, bool Done = false);
