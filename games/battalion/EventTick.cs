// The battle second an event happened ("t123 ..."), -1 for one without (the new battle's).
int EventTick(string e)
{
    int sp = e.IndexOf(' ');
    return sp > 1 && e[0] == 't' && int.TryParse(e.AsSpan(1, sp - 1), out int t) ? t : -1;
}
