int ScarStage(World w, int t)
{
    float v = w.Scar[t];
    return v >= w.C.Stage3 ? 3 : v >= w.C.Stage2 ? 2 : v >= w.C.Stage1 ? 1 : 0;
}
