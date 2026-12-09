// Every frame near or aboard the dropship: climbing in at a door boards it, and stepping out of a door (or falling out)
// leaves it; the host puts the body back into the world where it went out, moving as the dropship was.
void Embark(BodyReport Body)
{
    float t = Time;
    CraftInfo k = Server.Craft;
    if (!k.Exists || Down) return;
    Vector3 a = Body.Aboard;
    if (Seat == 0 && InBay(a) && t - CraftSent.At > 1)
        CraftSent = new Sent(t, [new ClientAction("board", k.Id, Vector3.Zero, Vector3.Zero, 0)]);
    else if (Seat == 6 && InCraft && OutOfCraft(a))
    {
        LeftAt = t;
        CraftSent = new Sent(t, [new ClientAction("leave", k.Id, Vector3.Zero, Vector3.Zero, 0)]);
    }
}
