Ctx MakeCtx(World w, UnitState u)
{
    Contact[] known = w.F[u.Side].Contacts.Values.Where(c => u.Type != UnitType.Log || c.Type != UnitType.Player).ToArray();
    return new Ctx(known, known.Where(c => c.Heard).ToArray(), known.Where(c => c.Type != UnitType.Log && !c.Heard).ToArray());
}
