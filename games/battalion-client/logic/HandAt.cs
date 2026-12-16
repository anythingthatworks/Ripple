// A point held in the hands, in front of the eye looking along fwd: so far to the right, down and ahead (m) - where the rifle's muzzle is.
Vector3 HandAt(Vector3 eye, Vector3 fwd, float right, float down, float ahead)
{
    Vector3 r = Vector3.Normalize(Vector3.Cross(fwd, MathF.Abs(fwd.Y) > 0.99f ? Vector3.UnitX : Vector3.UnitY));
    Vector3 up = Vector3.Cross(r, fwd);
    return eye + r * right - up * down + fwd * ahead;
}
