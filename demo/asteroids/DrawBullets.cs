void DrawBullets(Written<float> DeltaTime, in Vector2 Position, in bool Bullet)
{
    Screen += Circle(Position, 2, Color.Yellow);
}
