// Whether a squad can really hit an enemy one from where its men are: some man of it (eyes: where their weapons are when they step out, or stand up in their
// trench, to fire) has a clear shot, past walls, trees and the ground, at one of its bodies. Nine tries: each man once, at a different body each.
bool CanHit(HexMap m, float hm, ObstacleGrid obs, System.Collections.Generic.List<Vector3> eyes, System.Collections.Generic.List<Hitbox> targets)
{
    if (eyes.Count == 0 || targets.Count == 0) return false;
    for (int k = 0; k < Math.Min(9, eyes.Count * targets.Count); k++)
    {
        Hitbox t = targets[(k * 4 + k / eyes.Count) % targets.Count];
        if (ClearShot(m, hm, obs, eyes[k % eyes.Count], AimPoint(t, t.To))) return true;
    }
    return false;
}
