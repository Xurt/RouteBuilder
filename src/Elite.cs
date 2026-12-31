using System.Text.RegularExpressions;

namespace RouteBuilder;

/// <summary>
/// fill --no-elite: takes elite and dungeon quests out of the guides before filling, and the quests in them that cannot be
/// picked up without one. QuestieDB has no "elite" tag on quests, so a quest is elite when one of its objectives can only be
/// done by killing elites (elite, rare elite or boss; a rare that is not elite does not count): its kill target, or every
/// NPC that drops its item when nothing else gives it. A dungeon quest is one whose zone is a dungeon or battleground, or
/// whose targets only spawn in one.
/// </summary>
public static class Elite
{
    static readonly Regex StepRx = new(@"^step(\s|<<|$)", RegexOptions.Compiled);
    // lines that name a quest: (command, the quest IDs, their position in the line)
    static readonly Regex QuestCmdRx = new(@"^\.(accept|turnin|complete|abandon)\s+(\d+)", RegexOptions.Compiled);
    static readonly Regex CollectRx = new(@"^\.collect\s+\d+\s*,\s*\d+\s*,\s*(\d+)", RegexOptions.Compiled);
    static readonly Regex GuardRx = new(@"^(\s*\.(?:isOnQuest|isQuestComplete|isQuestTurnedIn)\s+)([\d,\s]+)(.*)$", RegexOptions.Compiled);
    static readonly Regex LabelRx = new(@"^#label\s+(\S+)", RegexOptions.Compiled);
    // a step still does something when it has a line starting with "." that is not one of these
    static readonly string[] Passive = { ".goto", ".mob", ".target", ".unitscan", ".use", ".itemcount", ".skipgossip", ".isOnQuest", ".isQuestComplete",
        ".isQuestTurnedIn", ".isQuestAvailable", ".isNotOnQuest", ".link", ".emote", ".timer", ".waypoint", ".dungeon", ".group", ".itemStackCount", ".isQuestAvailable" };

    static bool IsElite(NpcRow? n) => n is { Rank: 1 or 2 or 3 };
    const int DeeprunTram = 2257;          // listed with the instances, but a way between two cities
    const int ForeverAreas = 15000;        // Forever's own areas: some are instances only in name (a quest category)

    /// <summary>Why a quest is elite or a dungeon quest, or null.</summary>
    public static string? Why(GameData data, QuestRow r)
    {
        bool Inst(int a) => a != DeeprunTram && data.Instances.Contains(a);
        bool InInstance(int area) => Inst(area) || Inst(data.Parent(area));
        // a quest-giver, guard or other NPC on the player's side is talked to, not killed, however elite it is
        var sides = new List<string>();
        if (r.Races == 0 || Game.Races("Horde").Any(x => (r.Races & x.Bit) != 0)) sides.Add("Horde");
        if (r.Races == 0 || Game.Races("Alliance").Any(x => (r.Races & x.Bit) != 0)) sides.Add("Alliance");
        // (friendly to just that side, or friendly with NPC flags; wild beasts are "AH" with none)
        bool Foe(NpcRow? n) => IsElite(n) && !sides.Any(sd => n!.FriendlyTo(sd) || n.Friendly == (sd == "Horde" ? "H" : "A"));
        string AreaName(int id) => data.InstanceNames.GetValueOrDefault(id) is { Length: > 0 } dn ? dn : data.Areas.GetValueOrDefault(id)?.Name ?? $"area {id}";
        // (an area with no map bounds is not one: subzones such as Valley of Trials have none either)
        if (r.ZoneOrSort > 0 && r.ZoneOrSort < ForeverAreas && (InInstance(r.ZoneOrSort) || AreaName(r.ZoneOrSort).Contains("dungeon", StringComparison.OrdinalIgnoreCase)))
            return $"dungeon quest ({AreaName(r.ZoneOrSort)})";

        var spawns = new List<int>();   // where its targets are
        foreach (var (id, _) in r.KillNpcs)
        {
            var n = data.Npcs.GetValueOrDefault(id);
            if (Foe(n)) return $"elite: {n!.Name} is {Rank(n!)}";
            if (n != null) spawns.AddRange(n.Spawns.Keys);
        }
        foreach (var (ids, _) in r.KillCredits)
        {
            var ns = ids.Select(i => data.Npcs.GetValueOrDefault(i)).Where(n => n != null).ToList();
            if (ns.Count > 0 && ns.All(Foe)) return $"elite: {ns[0]!.Name} is {Rank(ns[0]!)}";
            spawns.AddRange(ns.SelectMany(n => n!.Spawns.Keys));
        }
        foreach (var (id, _) in r.NeedItems)
        {
            if (id == r.SourceItem || !data.Items.TryGetValue(id, out var it)) continue;
            var drops = it.NpcDrops.Select(i => data.Npcs.GetValueOrDefault(i)).Where(n => n != null).ToList();
            if (drops.Count > 0 && it.ObjectDrops.Count == 0 && it.Vendors.Count == 0 && drops.All(Foe))
                return $"elite: {it.Name} drops from {string.Join(", ", drops.Select(n => n!.Name).Distinct().Take(3))} ({Rank(drops[0]!)})";
            spawns.AddRange(drops.SelectMany(n => n!.Spawns.Keys));
            foreach (int o in it.ObjectDrops) if (data.Objects.TryGetValue(o, out var ob)) spawns.AddRange(ob.Spawns.Keys);
        }
        foreach (var (id, _) in r.UseObjects) if (data.Objects.TryGetValue(id, out var ob)) spawns.AddRange(ob.Spawns.Keys);
        if (spawns.Count > 0 && spawns.All(InInstance)) return $"dungeon quest (its targets are in {AreaName(Inst(spawns[0]) ? spawns[0] : data.Parent(spawns[0]))})";
        return null;
    }

    static string Rank(NpcRow n) => n.Rank switch { 2 => "a rare elite", 3 => "a boss", _ => "elite" };

    /// <summary>The quests to take out of these guides: elite and dungeon ones, and the ones that need one of them first.</summary>
    public static Dictionary<int, string> ToRemove(GameData data, IEnumerable<string> texts)
    {
        var ids = new HashSet<int>();
        foreach (var t in texts)
            foreach (var line in t.Split('\n'))
            {
                string l = line.Trim();
                if (QuestCmdRx.Match(l) is { Success: true } m) ids.Add(int.Parse(m.Groups[2].Value));
                else if (CollectRx.Match(l) is { Success: true } c) ids.Add(int.Parse(c.Groups[1].Value));
            }
        var gone = new Dictionary<int, string>();
        foreach (int q in ids)
            if (data.Quests.TryGetValue(q, out var r) && Why(data, r) is string why) gone[q] = why;
        // the guide's own mark: a step that picks a quest up with ".group" or ".group 2" (not ".group 0", and not one
        // tagged for some classes only)
        foreach (var t in texts)
        {
            var steps = Regex.Split(t, @"\n(?=\s*step(?:\s|<<|$))");
            foreach (var st in steps)
            {
                var ls = st.Split('\n').Select(l => l.Trim()).ToList();
                if (!ls.Any(l => Regex.IsMatch(l, @"^\.group(\s+[1-9]\d*)?\s*$"))) continue;
                foreach (var l in ls)
                    if (QuestCmdRx.Match(l) is { Success: true, Groups: var g } && g[1].Value == "accept" && int.Parse(g[2].Value) is int q && !gone.ContainsKey(q))
                        gone[q] = "the guide marks it as a group quest (.group)";
            }
        }
        // follow-ups: every quest it needs (PreGroup) has one gone, or every one of its either-or prerequisites is gone
        for (bool more = true; more;)
        {
            more = false;
            foreach (int q in ids)
            {
                if (gone.ContainsKey(q) || !data.Quests.TryGetValue(q, out var r)) continue;
                int need = r.PreGroup.FirstOrDefault(gone.ContainsKey);
                if (need == 0 && r.PreSingle.Count > 0 && r.PreSingle.All(gone.ContainsKey)) need = r.PreSingle[0];
                if (need == 0) continue;
                gone[q] = $"needs {data.Quests.GetValueOrDefault(need)?.Name ?? "quest " + need} [{need}] first, which is taken out";
                more = true;
            }
        }
        return gone;
    }

    /// <summary>
    /// The guide text without those quests: their .accept / .turnin / .complete / .collect / .abandon lines, and their IDs in
    /// .isOnQuest-style checks. A step whose checks only named them, or that did nothing else, goes; its #label moves to the
    /// next step.
    /// </summary>
    public static string Strip(string text, string file, Dictionary<int, string> gone, GameData data, List<string> notes)
    {
        if (gone.Count == 0) return text;
        return RxpServices.GuideRx.Replace(text, m =>
        {
            var body = m.Groups["body"];
            string nb = StripBody(body.Value, file, gone, data, notes);
            return m.Value[..(body.Index - m.Index)] + nb + m.Value[(body.Index + body.Length - m.Index)..];
        });
    }

    static string StripBody(string body, string file, Dictionary<int, string> gone, GameData data, List<string> notes)
    {
        string nl = body.Contains("\r\n") ? "\r\n" : "\n";
        var lines = body.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        string guide = lines.Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("#name "))?[6..].Trim() ?? Path.GetFileName(file);
        string Bare(string l)
        {
            string t = l.Trim(); int ti = t.LastIndexOf("<<", StringComparison.Ordinal);
            return ti > 0 && !t.StartsWith(">>") ? t[..ti].TrimEnd() : t;
        }
        string Q(int q) => $"{data.Quests.GetValueOrDefault(q)?.Name ?? "quest " + q} [{q}] ({gone[q]})";

        var starts = Enumerable.Range(0, lines.Count).Where(i => StepRx.IsMatch(lines[i].Trim())).ToList();
        if (starts.Count == 0) return body;
        var drop = new bool[lines.Count]; var put = new Dictionary<int, string>();
        var droppedLabels = new List<(string Label, int Step)>();   // labels of steps that go, and the step index they were on
        var stepGone = new bool[starts.Count];
        int changed = 0;
        for (int k = 0; k < starts.Count; k++)
        {
            int a = starts[k], b = k + 1 < starts.Count ? starts[k + 1] : lines.Count;
            var took = new List<int>(); bool guardGone = false, acted = false;
            for (int i = a + 1; i < b; i++)
            {
                string t = Bare(lines[i]);
                int q = QuestCmdRx.Match(t) is { Success: true } qm ? int.Parse(qm.Groups[2].Value) : CollectRx.Match(t) is { Success: true } cm ? int.Parse(cm.Groups[1].Value) : 0;
                if (q != 0 && gone.ContainsKey(q)) { drop[i] = true; took.Add(q); continue; }
                if (GuardRx.Match(lines[i]) is { Success: true } gm)
                {
                    var ids = gm.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(int.Parse).ToList();
                    var keep = ids.Where(x => !gone.ContainsKey(x)).ToList();
                    if (keep.Count == ids.Count) continue;
                    took.AddRange(ids.Where(gone.ContainsKey));
                    if (keep.Count == 0) guardGone = true;
                    else put[i] = gm.Groups[1].Value + string.Join(",", keep) + (gm.Groups[3].Value.StartsWith(" ") || gm.Groups[3].Value.Length == 0 ? "" : " ") + gm.Groups[3].Value;
                }
            }
            if (took.Count == 0) continue;
            changed++;
            for (int i = a + 1; i < b; i++)
            {
                if (drop[i]) continue;
                string t = Bare(lines[i]);
                if (t.StartsWith(".") && !Passive.Any(p => t == p || t.StartsWith(p + " ") || t.StartsWith(p + ","))) acted = true;
            }
            string names = string.Join("; ", took.Distinct().Select(Q));
            if (guardGone || !acted)
            {
                for (int i = a; i < b; i++)
                {
                    if (LabelRx.Match(lines[i].Trim()) is { Success: true } lm) droppedLabels.Add((lm.Groups[1].Value, k));
                    drop[i] = true;
                }
                // keep the blank lines between steps
                for (int i = b - 1; i > a && lines[i].Trim().Length == 0; i--) drop[i] = false;
                stepGone[k] = true;
                notes.Add($"  {guide}: step {k + 1} taken out ({(guardGone ? "it only shows for" : "it only did")} {names})");
            }
            else notes.Add($"  {guide}: step {k + 1}: lines for {names} taken out");
        }
        // a label on a step that went: on the next step that stays, or the steps that pointed at it point at that one's label
        foreach (var (label, k) in droppedLabels)
        {
            int next = Enumerable.Range(k + 1, starts.Count - k - 1).FirstOrDefault(x => !stepGone[x], -1);
            if (next < 0) { notes.Add($"  {guide}: #label {label} was on a step taken out at the end of the guide: check the steps that use it"); continue; }
            int a = starts[next], b = next + 1 < starts.Count ? starts[next + 1] : lines.Count;
            string? has = Enumerable.Range(a + 1, b - a - 1).Select(i => LabelRx.Match(lines[i].Trim())).FirstOrDefault(x => x.Success)?.Groups[1].Value;
            if (has == null)
            {
                string ind = Enumerable.Range(a + 1, b - a - 1).Select(i => lines[i]).FirstOrDefault(l => l.Trim().Length > 0) is string f ? Regex.Match(f, @"^\s*").Value : "    ";
                put[a] = (put.GetValueOrDefault(a) ?? lines[a]) + nl + ind + "#label " + label;
            }
            else
                for (int i = 0; i < lines.Count; i++)
                    if (!drop[i] && Regex.IsMatch(lines[i], $@"^\s*#(completewith|requires)\s+{Regex.Escape(label)}\s*$"))
                        put[i] = Regex.Replace(lines[i], $@"{Regex.Escape(label)}\s*$", has);
        }
        if (changed == 0) return body;
        var o = new List<string>();
        for (int i = 0; i < lines.Count; i++) if (!drop[i]) o.Add(put.GetValueOrDefault(i) ?? lines[i]);
        return string.Join(nl, o);
    }
}
