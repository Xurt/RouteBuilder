using System.Text;
using System.Text.RegularExpressions;

namespace RouteBuilder;

/// <summary>
/// "sticky": keeps a quest that starts from a dropped item on screen until you leave the area.
///
/// RestedXP closes a "#completewith next" step as soon as the next step is done. For a drop that starts a quest (a Talking
/// Head from the Rot Hides, Owatanka's Tailspike) that is the step for the quest you are killing those mobs for, so if its
/// objectives finish before the item drops, the pickup step closes and the quest is gone from the guide. This makes such a
/// step "#sticky" with "#completewith" the step where that other quest is handed in (labelled for it if needed), and does
/// the same for the dropped quest's own steps (its objectives, its hand-in) that come before that point, so they still show
/// if the item drops late. Text only: no QuestieDB needed. The guides are copied to --out; --from is never changed.
/// </summary>
public static class Sticky
{
    static readonly Regex StepRx = new(@"^step(\s|<<|$)", RegexOptions.Compiled);
    static readonly Regex AcceptRx = new(@"^\.accept\s+(\d+)\s*(?:>>\s*(.*))?", RegexOptions.Compiled);
    static readonly Regex CompleteRx = new(@"^\.complete\s+(\d+)", RegexOptions.Compiled);
    static readonly Regex TurninRx = new(@"^\.turnin\s+(\d+)\s*(?:>>\s*(.*))?", RegexOptions.Compiled);
    static readonly Regex OnQuestRx = new(@"^\.isOnQuest\s+([\d,\s]+)", RegexOptions.Compiled);
    static readonly Regex CollectRx = new(@"^\.collect\s+\d+\s*,\s*\d+\s*,\s*(\d+)", RegexOptions.Compiled);
    static readonly Regex ObjRx = new(@"^\.complete\s+(\d+)(?:\s*,\s*(\d+))?", RegexOptions.Compiled);
    static readonly Regex CollectFullRx = new(@"^\.collect\s+(\d+)\s*,\s*\d+\s*,\s*(\d+)(?:\s*,\s*(\d+))?", RegexOptions.Compiled);
    static readonly Regex LabelRx = new(@"^#label\s+(\S+)", RegexOptions.Compiled);

    sealed class Step
    {
        public int Line, No; public string Head = "";
        public List<string> Body = new();      // trimmed, with any "<< ..." tag taken off
        public bool Tagged => Head.Contains("<<");
        public bool Has(string s) => Body.Any(b => b == s || b.StartsWith(s + " "));
        public IEnumerable<int> Ids(Regex rx) => Body.Select(b => rx.Match(b)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value));
        /// <summary>Its quest objectives: (quest, objective number or 0, item or 0) from .complete and .collect ...,quest.</summary>
        public List<(int Q, int Obj, int Item)> Goals()
        {
            var o = new List<(int, int, int)>();
            foreach (var b in Body)
                if (ObjRx.Match(b) is { Success: true } c) o.Add((int.Parse(c.Groups[1].Value), c.Groups[2].Success ? int.Parse(c.Groups[2].Value) : 0, 0));
                else if (CollectFullRx.Match(b) is { Success: true } k && int.Parse(k.Groups[2].Value) > 0)
                    o.Add((int.Parse(k.Groups[2].Value), k.Groups[3].Success ? int.Parse(k.Groups[3].Value) : 0, int.Parse(k.Groups[1].Value)));
            return o;
        }
        public bool Along => Body.Any(b => b.StartsWith("#completewith"));
        public string? Label => Body.Select(b => LabelRx.Match(b)).FirstOrDefault(m => m.Success)?.Groups[1].Value;
        public string What()
        {
            foreach (var b in Body)
                if (TurninRx.Match(b) is { Success: true } t) return t.Groups[2].Value.Length > 0 ? t.Groups[2].Value.Trim() : "turn in " + t.Groups[1].Value;
            foreach (var b in Body)
                if (AcceptRx.Match(b) is { Success: true } a) return a.Groups[2].Value.Length > 0 ? a.Groups[2].Value.Trim() : "accept " + a.Groups[1].Value;
            var x = Body.FirstOrDefault(b => b.StartsWith(">>")) ?? Body.FirstOrDefault(b => b.StartsWith(".")) ?? "a step";
            x = Regex.Replace(x.TrimStart('>'), @"\|c[0-9A-Fa-f]{8}|\|cRXP_[A-Z]+_|\|r|\|T[^|]*\|t", "").Trim();
            return x.Length > 50 ? x[..50] + "..." : x;
        }
    }

    public static int Run(Dictionary<string, string> opt)
    {
        string from = (opt.GetValueOrDefault("from") ?? throw new InvalidOperationException("sticky needs --from <folder of guide .lua files>")).Trim().TrimEnd('"');
        if (!Directory.Exists(from)) throw new InvalidOperationException($"--from: folder not found: {from}");
        string outDir = opt.GetValueOrDefault("out", "sticky");
        if (Path.GetFullPath(outDir).TrimEnd(Path.DirectorySeparatorChar).Equals(Path.GetFullPath(from).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("--out must be a different folder from --from (the guides there are kept as they are)");
        Directory.CreateDirectory(outDir);
        bool untilDone = opt.ContainsKey("until-done");

        var report = new List<string>(); int files = 0, changed = 0, fixes = 0, skipped = 0;
        foreach (var path in Directory.EnumerateFiles(from, "*.lua").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string text = File.ReadAllText(path); files++;
            var notes = new List<string>(); int n = 0;
            string fixedText = RxpServices.GuideRx.Replace(text, m =>
            {
                var body = m.Groups["body"];
                string nb = FixBody(body.Value, notes, ref n, ref skipped, untilDone);
                return m.Value[..(body.Index - m.Index)] + nb + m.Value[(body.Index + body.Length - m.Index)..];
            });
            File.WriteAllText(Path.Combine(outDir, Path.GetFileName(path)), fixedText);
            if (notes.Count == 0) continue;
            report.Add(Path.GetFileName(path)); report.AddRange(notes); report.Add("");
            if (n > 0) changed++;
            fixes += n;
        }
        if (files == 0) throw new InvalidOperationException($"no .lua files in {from}");
        report.Insert(0, $"RouteBuilder sticky: {fixes} step{(fixes == 1 ? "" : "s")} kept on screen (drop-started quests, and as-you-go objectives no later step does) in {changed} of {files} files.");
        report.Insert(1, "");
        File.WriteAllLines(Path.Combine(outDir, "sticky.report.txt"), report);
        Console.WriteLine($"{fixes} steps made sticky in {changed} of {files} files{(skipped > 0 ? $", {skipped} left as they were (see the report)" : "")}.");
        Console.WriteLine($"Guides written to {Path.GetFullPath(outDir)}; sticky.report.txt there lists every change.");
        return 0;
    }

    static string FixBody(string body, List<string> notes, ref int fixes, ref int skipped, bool untilDone)
    {
        int nFix = 0, nSkip = 0;
        string nl = body.Contains("\r\n") ? "\r\n" : "\n";
        var lines = body.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        string guide = lines.Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("#name "))?[6..].Trim() ?? "(no #name)";

        var steps = new List<Step>();
        for (int i = 0; i < lines.Count; i++)
        {
            string t = lines[i].Trim();
            if (StepRx.IsMatch(t)) { steps.Add(new Step { Line = i, No = steps.Count + 1, Head = t }); continue; }
            if (steps.Count == 0 || t.Length == 0 || t.StartsWith("--")) continue;
            int ti = t.LastIndexOf("<<", StringComparison.Ordinal);
            if (ti > 0 && !t.StartsWith(">>")) t = t[..ti].TrimEnd();
            steps[^1].Body.Add(t);
        }
        var labels = steps.Select(s => s.Label).Where(l => l != null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var newLabels = new Dictionary<Step, string>();

        // the edits, by line: lines to put after a step's "step" line, and lines to replace
        var addAfter = new Dictionary<int, List<string>>(); var replace = new Dictionary<int, string?>();   // null: the line goes
        string Indent(Step s) => Regex.Match(lines.Skip(s.Line + 1).FirstOrDefault(l => l.Trim().Length > 0) ?? "    ", @"^\s*").Value is { Length: > 0 } ind ? ind : "    ";
        void Add(Step s, string l) { if (!addAfter.TryGetValue(s.Line, out var a)) addAfter[s.Line] = a = new(); a.Add(Indent(s) + l); }
        int LineOf(Step s, Func<string, bool> f)
        {
            int end = s.No < steps.Count ? steps[s.No].Line : lines.Count;
            for (int i = s.Line + 1; i < end; i++) if (f(lines[i].Trim())) return i;
            return -1;
        }

        // the label of the step a sticky step lasts until: its own, or one put on it
        string LabelFor(Step end, int q)
        {
            if ((end.Label ?? newLabels.GetValueOrDefault(end)) is string have) return have;
            string label = "TurnIn" + q;
            for (int sfx = 2; labels.Contains(label); sfx++) label = "TurnIn" + q + "_" + sfx;
            labels.Add(label); newLabels[end] = label;
            Add(end, "#label " + label);
            return label;
        }
        Step? HandIn(int q, int after)
        {
            var ends = steps.Skip(after + 1).Where(x => x.Ids(TurninRx).Contains(q)).ToList();
            return ends.FirstOrDefault(x => !x.Tagged) ?? ends.FirstOrDefault();
        }
        // sticky until that label's step, or (no label: --until-done) until it is done
        void MakeSticky(Step s, string? label)
        {
            int cw = LineOf(s, l => l == "#completewith next" || l.StartsWith("#completewith next "));
            string ind = Regex.Match(lines[cw], @"^\s*").Value;
            if (label == null) { replace[cw] = s.Has("#sticky") ? null : ind + "#sticky"; return; }
            replace[cw] = ind + "#completewith " + label;
            if (!s.Has("#sticky")) Add(s, "#sticky");
        }

        // an "as you go" objective step (kill these, loot that, on the way): when it closes with the next step and no later
        // step does that objective again before the hand-in, the player reaches the hand-in without it and nothing says
        // where to get it. Sticky, until the quest's own hand-in.
        void AsYouGo(int k)
        {
            var s = steps[k]; var goals = s.Goals();
            if (goals.Count == 0) return;
            var open = new List<(int Q, int Obj, int Item)>(); var ends = new List<Step>(); var noEnd = new HashSet<int>();
            foreach (var g in goals)
            {
                var end = HandIn(g.Q, k);
                if (end == null) { noEnd.Add(g.Q); if (!untilDone) continue; }
                // done again by a step the guide waits on, before (or at) the hand-in (or the end of the guide)
                bool again = steps.Skip(k + 1).TakeWhile(x => end == null || x.No <= end.No).Where(x => !x.Along).SelectMany(x => x.Goals()).Any(h => h.Q == g.Q
                    && (g.Item != 0 && h.Item == g.Item || g.Obj == 0 || h.Obj == 0 || g.Obj == h.Obj || g.Item != 0 && g.Obj == 0));
                if (again) continue;
                open.Add(g); if (end != null) ends.Add(end);
            }
            if (open.Count == 0)
            {
                if (noEnd.Count > 0) { notes.Add($"  {guide}: step {s.No} ({s.What()}): left as it was, quest {string.Join("/", noEnd)} is not handed in later in this guide"); nSkip++; }
                return;
            }
            string what = string.Join(", ", open.Select(o => o.Item != 0 ? $"item {o.Item} for {o.Q}" : o.Obj != 0 ? $"{o.Q} objective {o.Obj}" : $"{o.Q}").Distinct());
            if (untilDone)
            {
                MakeSticky(s, null); nFix++;
                notes.Add($"  {guide}: step {s.No} ({s.What()}): #sticky until done; no later step does {what} again"
                          + (noEnd.Count > 0 ? $" (quest {string.Join("/", noEnd)} is not handed in in this guide)" : " before the hand-in"));
                return;
            }
            // until the last of those hand-ins
            var last = ends.OrderBy(e => e.No).Last();
            string label = LabelFor(last, last.Ids(TurninRx).First(q => open.Any(o => o.Q == q)));
            MakeSticky(s, label);
            nFix++;
            notes.Add($"  {guide}: step {s.No} ({s.What()}): #sticky, #completewith {label} (step {last.No}: {last.What()}{(last.Label == null ? ", label put on it" : "")}); no later step does {what} again before the hand-in"
                      + (noEnd.Count > 0 ? $" (quest {string.Join("/", noEnd)} is not handed in in this guide)" : ""));
        }

        for (int k = 0; k < steps.Count; k++)
        {
            var s = steps[k];
            if (!s.Has("#completewith next")) continue;
            var acc = s.Ids(AcceptRx).ToList();
            // a quest that starts from an item: the step collects it for that quest, or uses it
            if (acc.Count == 0 || !s.Ids(CollectRx).Any(acc.Contains) && !s.Body.Any(b => b.StartsWith(".use")))
            {
                AsYouGo(k);
                continue;
            }
            int q = acc[0];
            string name = s.What();
            if (untilDone)
            {
                // sticky until picked up; its own steps after it (objectives, hand-in) too, so they show whenever it drops
                MakeSticky(s, null);
                var mine = new List<string>();
                foreach (var x in steps.Skip(k + 1))
                {
                    if (!x.Ids(TurninRx).Contains(q) && !x.Ids(CompleteRx).Contains(q)) continue;
                    if (x.Body.Any(b => b.StartsWith("#completewith") || b.StartsWith("#sticky"))) { mine.Add($"step {x.No} ({x.What()}) has its own #completewith/#sticky, left as it was"); continue; }
                    Add(x, "#sticky"); mine.Add($"step {x.No} ({x.What()}) made sticky too");
                }
                nFix++;
                notes.Add($"  {guide}: step {s.No} ({name}): #sticky until done" + (mine.Count > 0 ? "; " + string.Join("; ", mine) : ""));
                continue;
            }

            // the quest(s) the player is doing meanwhile: what the step it closes with works on (past any other
            // "#completewith next" steps in between, which close with the same step)
            var work = new HashSet<int>(); int j = k + 1;
            for (; j < steps.Count; j++)
            {
                work.UnionWith(steps[j].Ids(CompleteRx)); foreach (var b in steps[j].Body) if (OnQuestRx.Match(b) is { Success: true } oq) foreach (var x in oq.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) work.Add(int.Parse(x));
                if (!steps[j].Has("#completewith next")) break;
            }
            work.ExceptWith(acc);
            if (work.Count == 0) { notes.Add($"  {guide}: step {s.No} ({name}): left as it was, the step after it works on no quest to wait for"); nSkip++; continue; }
            // where the player leaves: the hand-in of one of those (one everyone does, if there is one)
            var ends = steps.Skip(j + 1).Where(x => x.Ids(TurninRx).Any(work.Contains)).ToList();
            var end = ends.FirstOrDefault(x => !x.Tagged) ?? ends.FirstOrDefault();
            if (end == null) { notes.Add($"  {guide}: step {s.No} ({name}): left as it was, quest {string.Join("/", work)} is not handed in later in this guide"); nSkip++; continue; }

            string label = LabelFor(end, end.Ids(TurninRx).First(work.Contains));
            // the pickup step: sticky, until that hand-in
            MakeSticky(s, label);
            var also = new List<string>();
            // the dropped quest's own steps before that point: sticky too, or they are passed (and skipped) before it drops
            foreach (var x in steps.Skip(k + 1).TakeWhile(x => x != end))
            {
                if (!x.Ids(TurninRx).Contains(q) && !x.Ids(CompleteRx).Contains(q)) continue;
                if (x.Body.Any(b => b.StartsWith("#completewith") || b.StartsWith("#sticky"))) { also.Add($"step {x.No} ({x.What()}) has its own #completewith/#sticky, left as it was"); continue; }
                Add(x, "#sticky"); Add(x, "#completewith " + label);
                also.Add($"step {x.No} ({x.What()}) made sticky too");
            }
            nFix++;
            notes.Add($"  {guide}: step {s.No} ({name}): #sticky, #completewith {label} (step {end.No}: {end.What()}{(end.Label == null ? ", label put on it" : "")})"
                      + (also.Count > 0 ? "; " + string.Join("; ", also) : ""));
        }
        fixes += nFix; skipped += nSkip;
        if (addAfter.Count == 0 && replace.Count == 0) return body;

        var o = new List<string>();
        for (int i = 0; i < lines.Count; i++)
        {
            if (!replace.TryGetValue(i, out var r)) o.Add(lines[i]);
            else if (r != null) o.Add(r);
            if (addAfter.TryGetValue(i, out var a)) o.AddRange(a.Distinct());
        }
        return string.Join(nl, o);
    }
}
