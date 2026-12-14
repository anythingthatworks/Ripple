// Whether a shell on hex t would come down within Config.DangerClose hexes of a friendly unit: batteries hold their fire there, so a barrage
// lifts when its own side goes in.
bool DangerClose(World w, int side, int t)
{
    foreach (UnitState v in w.U) if (v.Alive && v.Side == side && Hdist(w.M, v.Tile, t) <= w.C.DangerClose) return true;
    return false;
}
