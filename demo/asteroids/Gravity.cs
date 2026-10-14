void Gravity(Written<float> DeltaTime, ref Vector2 Velocity, in Vector2 Position)
{
    if (!BlackHoleEnabled) return;

    var center = new Vector2(ScreenWidth / 2f, ScreenHeight / 2f);
    Velocity += BlackHolePull(Position, center, BlackHoleMass) * DeltaTime.Value;
}
