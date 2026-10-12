void LoseLife()
{
    foreach (var hit in ShipHits)
        Lives = Math.Max(0, Lives - 1);
}
