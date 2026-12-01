// What a deciding unit knows: every contact of its side, the heard-only ones, and the targetable combat ones.
record Ctx(Contact[] Known, Contact[] Heard, Contact[] CombatKnown);
