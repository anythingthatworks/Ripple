// A side while a phase works on it.
record FacW
{
    public int F { get; set; }
    public SideStats S { get; set; }
    public ImmutableSortedDictionary<int, Contact>.Builder Contacts { get; set; }
    public int[] VisCnt { get; set; }
    public float[] Th { get; set; }
    public float[] ThLog { get; set; }
    public float[] Fr { get; set; }
    public float[] En { get; set; }
    public ImmutableSortedDictionary<int, float>.Builder Pin { get; set; }
    public int Base { get; set; }
}
