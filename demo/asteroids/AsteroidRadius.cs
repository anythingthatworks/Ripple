float AsteroidRadius(Size size) => size switch
{
    Size.Large => 40,
    Size.Medium => 22,
    _ => 12,
};
