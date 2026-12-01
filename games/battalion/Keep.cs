// The stored array if nothing changed (so nothing downstream reruns), else the new contents.
ImmutableArray<T> Keep<T>(ImmutableArray<T> old, T[] now) => !old.IsDefault && old.Length == now.Length && old.SequenceEqual(now) ? old : [.. now];
