// A tool on the status line: bracketed in capitals when held.
string ToolTag(int held, int key, string name) => held == key ? $"[{key} {name}]" : $"{key} {name.ToLowerInvariant()}";
