// Whether a squad can really hit an enemy one from where its men are: some of up to three of them (eyes: where their weapons are when
// they step out to fire) has a clear shot, past walls, trees and the ground, at some of up to three of its bodies.
bool CanHit(HexMap m, float hm, ObstacleGrid obs, System.Collections.Generic.List<Vector3> eyes, System.Collections.Generic.List<Hitbox> targets)
{
    int a = Math.Min(3, eyes.Count), b = Math.Min(3, targets.Count);
    for (int k = 0; k < a * b; k++)
    {
        // a different man each time, and a different target each round of them
        Vector3 eye = eyes[k % a * eyes.Count / a];
        Hitbox t = targets[(k / a + k) % b * targets.Count / b];
        if (ClearShot(m, hm, obs, eye, AimPoint(t, t.To))) return true;
    }
    return false;
}
