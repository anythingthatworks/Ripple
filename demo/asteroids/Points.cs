// Smaller asteroids are harder to hit, so they are worth more.
int Points(Size size) => size switch
{
    Size.Large => 20,
    Size.Medium => 50,
    _ => 100,
};
