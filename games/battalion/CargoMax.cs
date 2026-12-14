// What a truck unit can carry: LogCapacity with both its trucks, half with one.
float CargoMax(World w, UnitState u) => w.C.LogCapacity * u.Fit / 100;
