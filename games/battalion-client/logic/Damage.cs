void Damage(Changed<float> Health)
{
    if (Health.New < Health.Old - 0.5f) LastHurt = new Hurt(Time, Health.Old - Health.New);
}
