ImmutableArray<string> MergeEvents(ImmutableArray<string> old, ImmutableArray<string>.Builder add)
{
    if (add.Count == 0) return old;
    return add.AsEnumerable().Reverse().Concat(old).Take(200).ToImmutableArray();
}
