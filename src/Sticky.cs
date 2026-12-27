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
    static readonly Regex LabelRx = new(@"^#label\s+(\S+)", RegexOptions.Compiled);

    sealed class Step
    {
        public int Line, No; public string Head = "";
        public List<string> Body = new();      // trimmed, with any "<< ..." tag taken off
        public bool Tagged => Head.Contains("<<");
        public bool Has(string s) => Body.Any(b => b == s || b.StartsWith(s + " "));
        public IEnumerable<int> Ids(Regex rx) => Body.Select(b => rx.Match(b)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value));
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

        var report = new List<string>(); int files = 0, changed = 0, fixes = 0, skipped = 0;
        foreach (var path in Directory.EnumerateFiles(from, "*.lua").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string text = File.ReadAllText(path); files++;
            var notes = new List<string>(); int n = 0;
            string fixedText = RxpServices.GuideRx.Replace(text, m =>
            {
                var body = m.Groups["body"];
                string nb = FixBody(body.Value, notes, ref n, ref skipped);
                return m.Value[..(body.Index - m.Index)] + nb + m.Value[(body.Index + body.Length - m.Index)..];
            });
            File.WriteAllText(Path.Combine(outDir, Path.GetFileName(path)), fixedText);
            if (notes.Count == 0) continue;
            report.Add(Path.GetFileName(path)); report.AddRange(notes); report.Add("");
            if (n > 0) changed++;
            fixes += n;
        }
        if (files == 0) throw new InvalidOperationException($"no .lua files in {from}");
        report.Insert(0, $"RouteBuilder sticky: {fixes} drop-started quest step{(fixes == 1 ? "" : "s")} kept on screen in {changed} of {files} files.");
        report.Insert(1, "");
        File.WriteAllLines(Path.Combine(outDir, "sticky.report.txt"), report);
        Console.WriteLine($"{fixes} drop-started quest steps made sticky in {changed} of {files} files{(skipped > 0 ? $", {skipped} left as they were (see the report)" : "")}.");
        Console.WriteLine($"Guides written to {Path.GetFullPath(outDir)}; sticky.report.txt there lists every change.");
        return 0;
    }

    static string FixBody(string body, List<string> notes, ref int fixes, ref int skipped)
    {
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
        var addAfter = new Dictionary<int, List<string>>(); var replace = new Dictionary<int, string>();
        string Indent(Step s) => Regex.Match(lines.Skip(s.Line + 1).FirstOrDefault(l => l.Trim().Length > 0) ?? "    ", @"^\s*").Value is { Length: > 0 } ind ? ind : "    ";
        void Add(Step s, string l) { if (!addAfter.TryGetValue(s.Line, out var a)) addAfter[s.Line] = a = new(); a.Add(Indent(s) + l); }
        int LineOf(Step s, Func<string, bool> f)
        {
            int end = s.No < steps.Count ? steps[s.No].Line : lines.Count;
            for (int i = s.Line + 1; i < end; i++) if (f(lines[i].Trim())) return i;
            return -1;
        }

        for (int k = 0; k < steps.Count; k++)
        {
            var s = steps[k];
            if (!s.Has("#completewith next")) continue;
            var acc = s.Ids(AcceptRx).ToList();
            if (acc.Count == 0) continue;
            // a quest that starts from an item: the step collects it for that quest, or uses it
            if (!s.Ids(CollectRx).Any(acc.Contains) && !s.Body.Any(b => b.StartsWith(".use"))) continue;
            int q = acc[0];
            string name = s.What();

            // the quest(s) the player is doing meanwhile: what the step it closes with works on (past any other
            // "#completewith next" steps in between, which close with the same step)
            var work = new HashSet<int>(); int j = k + 1;
            for (; j < steps.Count; j++)
            {
                work.UnionWith(steps[j].Ids(CompleteRx)); foreach (var b in steps[j].Body) if (OnQuestRx.Match(b) is { Success: true } oq) foreach (var x in oq.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) work.Add(int.Parse(x));
                if (!steps[j].Has("#completewith next")) break;
            }
            work.ExceptWith(acc);
            if (work.Count == 0) { notes.Add($"  {guide}: step {s.No} ({name}): left as it was, the step after it works on no quest to wait for"); skipped++; continue; }
            // where the player leaves: the hand-in of one of those (one everyone does, if there is one)
            var ends = steps.Skip(j + 1).Where(x => x.Ids(TurninRx).Any(work.Contains)).ToList();
            var end = ends.FirstOrDefault(x => !x.Tagged) ?? ends.FirstOrDefault();
            if (end == null) { notes.Add($"  {guide}: step {s.No} ({name}): left as it was, quest {string.Join("/", work)} is not handed in later in this guide"); skipped++; continue; }

            string? label = end.Label ?? newLabels.GetValueOrDefault(end);
            if (label == null)
            {
                label = "TurnIn" + end.Ids(TurninRx).First(work.Contains);
                for (int sfx = 2; labels.Contains(label); sfx++) label = "TurnIn" + end.Ids(TurninRx).First(work.Contains) + "_" + sfx;
                labels.Add(label); newLabels[end] = label;
                Add(end, "#label " + label);
            }
            // the pickup step: sticky, until that hand-in
            int cw = LineOf(s, l => l == "#completewith next" || l.StartsWith("#completewith next "));
            replace[cw] = Regex.Match(lines[cw], @"^\s*").Value + "#completewith " + label;
            if (!s.Has("#sticky")) Add(s, "#sticky");
            var also = new List<string>();
            // the dropped quest's own steps before that point: sticky too, or they are passed (and skipped) before it drops
            foreach (var x in steps.Skip(k + 1).TakeWhile(x => x != end))
            {
                if (!x.Ids(TurninRx).Contains(q) && !x.Ids(CompleteRx).Contains(q)) continue;
                if (x.Body.Any(b => b.StartsWith("#completewith") || b.StartsWith("#sticky"))) { also.Add($"step {x.No} ({x.What()}) has its own #completewith/#sticky, left as it was"); continue; }
                Add(x, "#sticky"); Add(x, "#completewith " + label);
                also.Add($"step {x.No} ({x.What()}) made sticky too");
            }
            fixes++;
            notes.Add($"  {guide}: step {s.No} ({name}): #sticky, #completewith {label} (step {end.No}: {end.What()}{(end.Label == null ? ", label put on it" : "")})"
                      + (also.Count > 0 ? "; " + string.Join("; ", also) : ""));
        }
        if (addAfter.Count == 0 && replace.Count == 0) return body;

        var o = new List<string>();
        for (int i = 0; i < lines.Count; i++)
        {
            o.Add(replace.TryGetValue(i, out var r) ? r : lines[i]);
            if (addAfter.TryGetValue(i, out var a)) o.AddRange(a.Distinct());
        }
        return string.Join(nl, o);
    }
}
