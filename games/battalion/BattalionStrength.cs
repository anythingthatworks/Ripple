// A lead squad's battalion's mean strength (any other unit: its own).
float BattalionStrength(World w, UnitState u) =>
    u.Lead == u.Id ? w.U.Where(v => v.Alive && v.Lead == u.Id && v.Type != UnitType.Log).Select(v => v.Strength).DefaultIfEmpty(u.Strength).Average() : u.Strength;
