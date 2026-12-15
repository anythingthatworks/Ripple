// G: take hold of the nearest downed squad mate and drag him (he follows; E at the gunship takes him aboard), G again lets go.
void Drag(bool WantsDrag)
{
    if (!WantsDrag) return;
    float t = Time;
    if (Dragging is not null)
    {
        DragSent = new Sent(t, [new ClientAction("drag", -1, Vector3.Zero, Vector3.Zero, 0)]);
        DragNote = new Note("let go", t);
        return;
    }
    Mate m = NearDowned;
    if (m is null)
    {
        DragNote = new Note("nobody downed within reach to drag (G)", t);
        return;
    }
    DragSent = new Sent(t, [new ClientAction("drag", m.Client, Vector3.Zero, Vector3.Zero, 0)]);
    DragNote = new Note($"dragging {m.Name}: G lets go, E at the gunship takes him aboard", t);
}
