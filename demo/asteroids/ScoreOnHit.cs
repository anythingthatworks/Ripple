void ScoreOnHit()
{
    foreach (var hit in AsteroidHits)
        Score += Points(hit.Size);
}
