// The nearest living enemy body to p within range (that the bot has seen, if seenOnly; soldiers only, if softOnly).
(EnemyBody Body, float Dist) NearestEnemy(ImmutableArray<EnemyBody> enemies, Vector3 p, float range, ImmutableArray<int> seen, bool seenOnly, bool softOnly)
{
    EnemyBody best = null;
    float bd = range;
    foreach (EnemyBody e in enemies)
    {
        if (softOnly && e.Kind != "Inf") continue;
        if (seenOnly && !seen.Contains(e.Id)) continue;
        float d = new Vector2(e.Position.X - p.X, e.Position.Z - p.Z).Length();
        if (d < bd) { best = e; bd = d; }
    }
    return (best, bd);
}
