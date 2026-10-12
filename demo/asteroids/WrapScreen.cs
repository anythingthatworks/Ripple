// Everything that moves wraps around the screen edges.
void WrapScreen(ref Vector2 Position)
{
    Position = Wrap(Position, ScreenWidth, ScreenHeight);
}
