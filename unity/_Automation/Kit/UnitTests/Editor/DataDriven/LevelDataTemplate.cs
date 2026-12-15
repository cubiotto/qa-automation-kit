#if QA_AUTOMATION
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace QA.Automation.UnitTests.DataDriven
{
    /// Level data template (WP-U2): every level_spec row is one case. The game's own parser loads the level
    /// (LevelManager.LoadLevelDatas) and the level must have its size and keep every rule the spec lists (D-056).
    public sealed class LevelDataTemplate
    {
        const string Spec = "level_spec";
        static IUnitBindings B => ActiveUnitBindings.Current;
        static LevelSpec Load() => UnitSpecs.Load<LevelSpec>(Spec);

        public static IEnumerable<TestCaseData> Rows()
        {
            foreach (var l in Load().levels)
                yield return UnitCases.Case("UNIT-LVL-002", Spec, l.row, $"lv{l.id} {l.size}x{l.size}", null, l.id);
        }

        public static IEnumerable<TestCaseData> RangeRow()
        {
            var r = Load().range;
            yield return UnitCases.Case("UNIT-LVL-003", Spec, r.row, $"lv{r.first} to lv{r.last} shipped; lv{r.last + 1} not", null);
        }

        /// Negative control (RULES R8.2): the first level row with a planted size must fail.
        public static IEnumerable<TestCaseData> Controls()
        {
            var l = Load().levels.First();
            yield return UnitCases.Control("UNIT-LVL-902", $"level_spec lv{l.id} size {l.size + 1}", l.id);
        }

        [TestCaseSource(nameof(Rows))]
        public void LevelRow(int id) { var s = Load(); Judge(s, s.levels.First(l => l.id == id)); }

        [TestCaseSource(nameof(Controls))]
        public void Control(int id) { var s = Load(); var l = s.levels.First(x => x.id == id); l.size += 1; Judge(s, l); }

        [TestCaseSource(nameof(RangeRow))]
        public void Range()
        {
            var r = Load().range; var src = UnitSpecs.Name(Spec, r.row);
            var failures = new List<string>(); var notes = new List<string>();
            var missing = Enumerable.Range(r.first, r.last - r.first + 1).Where(n => !B.LevelExists(n)).ToList();
            if (missing.Count > 0) failures.Add($"levels expected lv{r.first}..lv{r.last} (source: {src}) but missing: {string.Join(", ", missing.Select(n => "lv" + n))}");
            if (B.LevelExists(r.last + 1)) failures.Add($"lv{r.last + 1} expected absent, the end of content (source: {src}) but the game finds it");
            notes.Add($"lv{r.first}..lv{r.last}: {r.last - r.first + 1 - missing.Count} found; lv{r.last + 1} {(B.LevelExists(r.last + 1) ? "found" : "absent")}");
            UnitCases.Judge($"{src} range", failures, notes);
        }

        static void Judge(LevelSpec spec, LevelRow l)
        {
            var failures = new List<string>(); var notes = new List<string>();
            var src = UnitSpecs.Name(Spec, l.row);
            var g = B.LoadLevel(l.id);
            if (g.Error != null) { UnitCases.Judge($"{src} lv{l.id}", new List<string> { $"lv{l.id} expected to load (source: {src}) but the game's parser failed: {g.Error}" }, notes); return; }
            notes.Add($"{g.How}: {g.Rows} x {g.Cols}, null cells {g.NullCells}");
            foreach (var rule in spec.rules)
            {
                var problem = Check(rule.id, g, l.size);
                if (problem == RuleUnknown) failures.Add($"rule '{rule.id}' ({rule.row}) has no check in the level template");
                else if (problem != null) failures.Add($"lv{l.id} {rule.id}: expected {rule.check} (source: {UnitSpecs.Name(Spec, rule.row)}; size from {src}) but {problem}");
            }
            UnitCases.Judge($"{src} lv{l.id}", failures, notes);
        }

        const string RuleUnknown = "(unknown rule)";

        /// One rule on one parsed level: null when it holds, else what was found.
        static string Check(string rule, LevelGrid g, int size)
        {
            var fossils = new List<(int r, int c)>();
            for (int r = 0; r < g.Rows; r++) for (int c = 0; c < g.Cols; c++) if (g.Fossil[r, c]) fossils.Add((r, c));
            switch (rule)
            {
                case "square":
                    return g.Rows == size && g.Cols == size && g.NullCells == 0 ? null : $"the level is {g.Rows} x {g.Cols} with {g.NullCells} missing cell(s)";
                case "colours":
                {
                    var used = new HashSet<int>();
                    for (int r = 0; r < g.Rows; r++) for (int c = 0; c < g.Cols; c++) used.Add(g.Colour[r, c]);
                    var outside = used.Where(x => x < 1 || x > size).OrderBy(x => x).ToList();
                    if (outside.Count > 0) return $"colour index(es) {string.Join(", ", outside)} are outside 1..{size}";
                    return used.Count == size ? null : $"{used.Count} colours are used";
                }
                case "fossil_per_row": return Counts(fossils.Select(f => f.r), g.Rows, "row");
                case "fossil_per_column": return Counts(fossils.Select(f => f.c), g.Cols, "column");
                case "fossil_per_colour":
                {
                    var colours = new HashSet<int>();
                    for (int r = 0; r < g.Rows; r++) for (int c = 0; c < g.Cols; c++) colours.Add(g.Colour[r, c]);
                    var by = fossils.GroupBy(f => g.Colour[f.r, f.c]).ToDictionary(x => x.Key, x => x.Count());
                    var bad = colours.Where(k => !by.TryGetValue(k, out var n) || n != 1).OrderBy(k => k).Select(k => $"colour {k}: {(by.TryGetValue(k, out var n) ? n : 0)}").ToList();
                    return bad.Count == 0 ? null : "fossils per colour " + string.Join("; ", bad);
                }
                case "fossils_apart":
                {
                    var touching = new List<string>();
                    for (int i = 0; i < fossils.Count; i++)
                        for (int j = i + 1; j < fossils.Count; j++)
                            if (Math.Abs(fossils[i].r - fossils[j].r) <= 1 && Math.Abs(fossils[i].c - fossils[j].c) <= 1)
                                touching.Add($"({fossils[i].r},{fossils[i].c})-({fossils[j].r},{fossils[j].c})");
                    return touching.Count == 0 ? null : "touching fossils " + string.Join(" ", touching);
                }
                default: return RuleUnknown;
            }
        }

        static string Counts(IEnumerable<int> index, int n, string what)
        {
            var by = index.GroupBy(i => i).ToDictionary(x => x.Key, x => x.Count());
            var bad = Enumerable.Range(0, n).Where(i => !by.TryGetValue(i, out var k) || k != 1).Select(i => $"{what} {i}: {(by.TryGetValue(i, out var k) ? k : 0)}").ToList();
            return bad.Count == 0 ? null : "fossils per " + string.Join("; ", bad);
        }
    }
}
#endif
