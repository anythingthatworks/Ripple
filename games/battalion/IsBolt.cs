// Whether a round is a bolt: rifles' and machine guns' ("rifle") and tank guns' ("tank"). Bolts fly straight at BoltSpeed, slow enough to see coming; rockets and shells fall under gravity.
bool IsBolt(string kind) => kind is "rifle" or "tank";
