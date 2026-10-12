bool CirclesOverlap(Vector2 a, float radiusA, Vector2 b, float radiusB) =>
    Vector2.DistanceSquared(a, b) < (radiusA + radiusB) * (radiusA + radiusB);
