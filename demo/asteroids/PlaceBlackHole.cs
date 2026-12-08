// From wave 2 on there is a black hole in the middle of the screen.
void PlaceBlackHole(int Wave)
{
    if (Wave >= 2 && BlackHole.Count == 0)
    {
        Entity hole = Spawn();
        Position[hole] = new Vector2(ScreenWidth / 2f, ScreenHeight / 2f);
        BlackHole[hole] = true;
    }
    if (Wave < 2)
        foreach ((Entity hole, bool _) in BlackHole) Destroy(hole);
}
