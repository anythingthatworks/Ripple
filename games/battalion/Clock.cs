void Clock(Written<float> DeltaTime)
{
    Phase = (Phase + 1) % 10;
}
