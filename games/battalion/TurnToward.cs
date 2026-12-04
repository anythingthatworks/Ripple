// An angle turned toward another by at most max radians.
float TurnToward(float from, float to, float max) => from + Math.Clamp(WrapPi(to - from), -max, max);
