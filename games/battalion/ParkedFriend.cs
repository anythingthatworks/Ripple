// A friendly unit parked (not moving) on hex t, other than u: 0 if none.
int ParkedFriend(World w, UnitState u, int t)
{
    foreach (UnitState o in w.U)
        if (o.Alive && o.Id != u.Id && o.Side == u.Side && o.Ride < 0 && o.Type != UnitType.Log && o.Tile == t && !o.Moving && !IsMid(o)) return o.Id;
    return 0;
}
