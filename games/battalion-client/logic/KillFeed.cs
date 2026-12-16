// The killfeed (top right): Blue's losses of the last 20 s of battle, newest first, at most six, each with what did it: a Red squad or Gepard,
// the gunship going down with him aboard, or bleeding out (killed by nobody). A player downed is marked ▼, one dead ✕.
string KillFeed
{
    get
    {
        ServerView s = Server;
        System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
        foreach (string e in s.Events)
        {
            int sp = e.IndexOf(' ');
            if (sp < 2 || e[0] != 't' || !int.TryParse(e.Substring(1, sp - 1), out int at) || s.SimTime - at > 20) continue;
            string rest = e.Substring(sp + 1);
            if (!rest.StartsWith("Blue ")) continue;
            int d = rest.IndexOf(" destroyed");
            int dn = rest.IndexOf(" down");
            bool dead = d >= 5;
            int cut = dead ? d : dn;
            if (cut < 5) continue;
            string who = rest.Substring(5, cut - 5);
            int by = rest.IndexOf(" by ", cut);
            string tick = "t" + at + " The gunship is down";
            string what = s.Events.Any(x => x.StartsWith(tick)) ? "gunship shot down" : by >= 0 ? rest.Substring(by + 4).Replace("Red Tank", "Red Gepard") : dead ? "bled out" : "down";
            lines.Add(what + (dead ? "   ✕   " : "   ▼   ") + who);
            if (lines.Count == 6) break;
        }
        return string.Join("\n", lines);
    }
}
