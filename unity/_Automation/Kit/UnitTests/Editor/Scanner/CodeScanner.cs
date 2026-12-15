#if QA_AUTOMATION
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace QA.Automation.UnitTests.Scanner
{
    /// The Code Scanner (WP-U1, RULES R16.2): reads the game's code and data into code facts, compares them with
    /// the owner's frozen expectations (Configs/Specs, D-037) before any build, and writes the report. Read only.
    /// Debug path: [QA][scan] log lines, the planted controls in every run, and the menu QA Automation/Code Scan.
    public static class CodeScanner
    {
        public static ScanResult Last { get; private set; }
        public static SourceScan LastScan { get; private set; }
        public static SpecSet LastSpecs { get; private set; }
        public static IScanBindings Bindings => ActiveScanBindings.Current;   // kit 0.2.0: the game's own bindings, found by the kit
        public static EventCatalog LastCatalog { get; private set; }
        public static GameMap LastMap { get; private set; }                 // WP-AUTO step 2 (D-067)
        public static GameCodeIndex LastIndex { get; private set; }
        public static GameMapCheck LastMapCheck { get; private set; }
        public static MapCompareResult LastMapCompare { get; private set; }

        static string ProjectRoot => Path.GetDirectoryName(Application.dataPath).Replace('\\', '/');
        /// WP-PICK (D-064): the committed catalog that automation builds bake (QASpecBaker).
        public static string CatalogPath => Path.GetFullPath(UnitPaths.Catalog);   // the game's folder (WP-AUTO step 5)

        /// The last commit that changed the game's own files (the frozen game: 32176a6), for code@<commit> sources.
        public static string GameCommit() => Git("log -1 --format=%h -- . :!Automation :!Assets/_Automation :!Assets/_Automation.meta") ?? "?";

        static void Log(string m) => Debug.Log("[QA][scan] " + m);

        /// -qaScanOut <dir> on the command line, else Automation/DebugLogs/scan/<ts>/.
        public static string OutDirFromCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-qaScanOut");
            if (i >= 0 && i + 1 < args.Length) return args[i + 1].Trim('"');
            return Path.Combine(ProjectRoot, "Automation", "DebugLogs", "scan", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        }

        /// The define set of the shipped Android game: the Editor's compile defines without Editor, QA and cheat
        /// defines, plus the target platform.
        public static HashSet<string> Defines(IScanBindings b)
        {
            var d = new HashSet<string>(EditorUserBuildSettings.activeScriptCompilationDefines.Where(x => !x.StartsWith("UNITY_EDITOR", StringComparison.Ordinal)));
            foreach (var x in b.DefinesDropped) d.Remove(x);
            foreach (var x in b.DefinesAdded) d.Add(x);
            return d;
        }

        public static SpecSet LoadSpecs()
        {
            var s = new SpecSet();
            try { s.Tracking = UnitSpecs.Load<TrackingPlanSpec>("tracking_plan"); s.TrackingRev = UnitSpecs.Revision("tracking_plan"); } catch (FileNotFoundException) { }
            try { s.Unlocks = UnitSpecs.Load<UnlockFlowSpec>("unlock_flow"); s.UnlocksRev = UnitSpecs.Revision("unlock_flow"); } catch (FileNotFoundException) { }
            try { s.Iap = UnitSpecs.Load<IapSpec>("iap_spec"); s.IapRev = UnitSpecs.Revision("iap_spec"); } catch (FileNotFoundException) { }
            return s;
        }

        /// Facts only (code + data), cached for the rest of this domain.
        public static SourceScan Scan()
        {
            if (LastScan != null) return LastScan;
            var b = Bindings; var sw = Stopwatch.StartNew();
            var facts = new CodeFacts
            {
                game = b.Game, commit = Git("rev-parse --short HEAD") ?? "?", generatedUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss") + " UTC",
                unity = Application.unityVersion, roots = b.SourceRoots.ToList(),
            };
            var defines = Defines(b);
            facts.defines = defines.OrderBy(x => x, StringComparer.Ordinal).ToList();
            Log($"defines ({defines.Count}): {string.Join(";", facts.defines)}");
            // pass 1 finds the declared types; reflection then reads their compiled values; pass 2 uses them
            var probe = SourceScan.Run(ProjectRoot, b, defines, new Dictionary<string, object>(), new CodeFacts());
            var declared = new HashSet<string>(probe.Index.Files.SelectMany(f => f.Types).Select(t => t.Name));
            var ambiguous = new HashSet<string>();
            var reflected = AssetScanner.Constants(declared, ambiguous);
            var scan = SourceScan.Run(ProjectRoot, b, defines, reflected, facts, ambiguous);
            AssetScanner.Buttons(b, facts);
            AssetScanner.Products(ProjectRoot, b, facts);
            AssetScanner.Levels(ProjectRoot, b, facts);
            facts.counts = new Dictionary<string, int>
            {
                ["files"] = facts.filesParsed, ["unparsed"] = facts.unparsed.Count, ["tracking"] = facts.tracking.Count, ["forwarders"] = facts.forwarders,
                ["constants"] = facts.constants.Count, ["prefs"] = facts.prefs.Count, ["buttons"] = facts.buttons.Count, ["listeners"] = facts.listeners.Count,
                ["products"] = facts.products.Count, ["levels"] = facts.levels.Count, ["chapters"] = facts.chapters.Count,
            };
            Log($"facts in {sw.ElapsedMilliseconds} ms: files {facts.filesParsed} (unparsed {facts.unparsed.Count}) · tracking sites {facts.tracking.Count} (+{facts.forwarders} forwarders) · constants {facts.constants.Count} (compiled = source {facts.crossCheck.agree}/{facts.crossCheck.constants}) · PlayerPrefs calls {facts.prefs.Count} · buttons {facts.buttons.Count} · listeners {facts.listeners.Count} · products {facts.products.Count} · levels {facts.levels.Count} · chapters {facts.chapters.Count}");
            foreach (var u in facts.unparsed) Log($"UNPARSED {u.where}: {u.what}");
            foreach (var d in facts.crossCheck.disagree) Log("constant mismatch: " + d);
            LastScan = scan;
            return scan;
        }

        public static ScanResult Run(string outDir = null)
        {
            outDir = outDir ?? OutDirFromCommandLine();
            var b = Bindings;
            var scan = Scan(); var facts = scan.Facts;
            var specs = LastSpecs = LoadSpecs();
            var r = new ScanResult { game = b.Game, commit = facts.commit, generatedUtc = facts.generatedUtc, unity = facts.unity, folder = outDir };
            foreach (var (name, rev) in new[] { ("tracking_plan", specs.TrackingRev), ("unlock_flow", specs.UnlocksRev), ("iap_spec", specs.IapRev) })
            {
                var path = Path.Combine(UnitSpecs.Folder, name + ".json");
                if (!File.Exists(path)) { r.specs.Add(new SpecUsed { name = name, source = "missing" }); continue; }
                r.specs.Add(new SpecUsed { name = name, revision = rev, sha = Sha(File.ReadAllBytes(path)), source = UnitPaths.Specs + "/" + name + ".json" });
            }
            r.seeds = Seeds();
            if (r.seeds.Count > 0) Log("game files changed in the working tree (seeds): " + string.Join(", ", r.seeds));

            r.expectations = ExpectationCompare.Compare(scan, specs, b, r.unexpected);
            r.toCheck = specs.Tracking?.ToCheck() ?? new List<string>();
            r.notTested = specs.Tracking?.events.Where(e => e.notTested).Select(e => e.name).ToList() ?? new List<string>();
            r.controls = ScanControls.Run(scan, specs, b, r.expectations);
            r.checks.Add(new ScanCheck { name = "source parsed", ok = facts.unparsed.Count == 0 && facts.filesParsed > 0, detail = $"{facts.filesParsed} files, {facts.unparsed.Count} unparsed" + (facts.unparsed.Count > 0 ? ": " + string.Join("; ", facts.unparsed.Take(5).Select(u => u.where + " " + u.what)) : "") });
            r.checks.Add(new ScanCheck { name = "compiled constants = source constants", ok = facts.crossCheck.constants > 0 && facts.crossCheck.disagree.Count == 0, detail = $"{facts.crossCheck.agree}/{facts.crossCheck.constants} agree" + (facts.crossCheck.disagree.Count > 0 ? ": " + string.Join("; ", facts.crossCheck.disagree.Take(5)) : "") + $" ({facts.crossCheck.sourceOnly} source only, {facts.crossCheck.reflectionOnly} compiled only, {facts.crossCheck.ambiguous} not compared: two types share the name)" });
            // kit 0.2.0: a kind of fact is required only when the bindings say the game has it (no IAP catalog = no
            // products, no levels folder = no level files); a planted control with nothing to plant on is "not run",
            // not a miss. Before, a game without IAP, levels or scenarios could never pass UNIT-SCAN-001 (L-017).
            var kinds = new List<(string, int)> { ("constants", facts.constants.Count) };
            bool hasSinks = (b.Sinks?.Count ?? 0) > 0, hasPrefabs = (b.PrefabRoots?.Count ?? 0) > 0;
            if (hasSinks) kinds.Add(("tracking sites", facts.tracking.Count));
            if (hasPrefabs) kinds.Add(("buttons", facts.buttons.Count));
            if (!string.IsNullOrEmpty(b.IapCatalog)) kinds.Add(("products", facts.products.Count));
            if (!string.IsNullOrEmpty(b.LevelsFolder)) kinds.Add(("levels", facts.levels.Count));
            if (!string.IsNullOrEmpty(b.ChaptersFolder)) kinds.Add(("chapters", facts.chapters.Count));
            var empty = kinds.Where(x => x.Item2 == 0).Select(x => x.Item1).ToList();
            var unbound = new[] { ("tracking sites", hasSinks), ("buttons", hasPrefabs), ("products", !string.IsNullOrEmpty(b.IapCatalog)), ("levels", !string.IsNullOrEmpty(b.LevelsFolder)), ("chapters", !string.IsNullOrEmpty(b.ChaptersFolder)) }.Where(x => !x.Item2).Select(x => x.Item1).ToList();
            r.checks.Add(new ScanCheck { name = "every kind of fact found", ok = empty.Count == 0, detail = (empty.Count == 0 ? "found: " + string.Join(", ", kinds.Select(k => k.Item1)) : "none found: " + string.Join(", ", empty) + " (the scanner bindings say the game has them)") + (unbound.Count > 0 ? "; not bound, so not looked for: " + string.Join(", ", unbound) : "") });
            var ran = r.controls.Where(c => c.id != null).ToList();
            r.checks.Add(new ScanCheck { name = "controls caught", ok = ran.Count > 0 && ran.All(c => c.matched), detail = ran.Count == 0 ? "no planted disagreement could run: the expected results have no row to plant on yet (fill the sheets, then Sync-Specs)" : $"{ran.Count(c => c.matched)}/{ran.Count} planted disagreements caught" + (ran.Count < r.controls.Count ? $"; {r.controls.Count - ran.Count} not run (this game's expected results have no row of that kind)" : "") });
            r.checks.Add(new ScanCheck { name = "every expectation judged", ok = r.expectations.Count > 0 && r.expectations.All(e => e.checkedAs != null || e.verdict == ScanVerdict.NotFound), detail = $"{r.expectations.Count} expectations from {r.specs.Count(s => s.source != "missing")} spec file(s)" + (r.expectations.Count == 0 ? " (no expected results yet: fill the sheets, then Sync-Specs)" : "") });

            bool bad = r.checks.Any(c => !c.ok) || r.expectations.Any(e => e.verdict != ScanVerdict.Pass && e.known == null);
            r.result = bad ? "FAIL" : "PASS";
            r.counts = new Dictionary<string, int>
            {
                ["expectations"] = r.expectations.Count, ["pass"] = r.expectations.Count(e => e.verdict == ScanVerdict.Pass),
                ["fail"] = r.expectations.Count(e => e.verdict == ScanVerdict.Fail), ["notFound"] = r.expectations.Count(e => e.verdict == ScanVerdict.NotFound),
                ["known"] = r.expectations.Count(e => e.verdict != ScanVerdict.Pass && e.known != null),
                ["value"] = r.expectations.Count(e => e.checkedAs == "value"), ["presence"] = r.expectations.Count(e => e.checkedAs == "presence"), ["exists"] = r.expectations.Count(e => e.checkedAs == "exists"),
                ["controls"] = ran.Count, ["controlsMatched"] = ran.Count(c => c.matched), ["controlsNotRun"] = r.controls.Count - ran.Count,
                ["toCheck"] = r.toCheck.Count, ["notTested"] = r.notTested.Count,
            };
            if (Environment.GetCommandLineArgs().Contains("-qaScanRoslynProbe")) r.roslynProbe = RoslynProbe.Run(scan, b);

            // WP-PICK (D-063, D-064): the event catalog. The committed copy is the one test builds bake; a seeded run
            // (the owner's planted game change) writes only its own report folder.
            var catalog = LastCatalog = EventCatalogBuilder.Build(scan, b, GameCommit());
            var catalogText = EventCatalogBuilder.ToJson(catalog);
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "event_catalog.json"), catalogText);
            r.catalog = new Dictionary<string, int> { ["events"] = catalog.events.Count, ["sent"] = catalog.events.Count(e => e.status == "sent"), ["noCaller"] = catalog.events.Count(e => e.status == "no-caller"), ["unused"] = catalog.events.Count(e => e.status == "unused") };
            if (r.seeds.Count == 0)
            {
                var committed = File.Exists(CatalogPath) ? File.ReadAllText(CatalogPath).Replace("\r\n", "\n") : null;
                if (committed != catalogText)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(CatalogPath));
                    File.WriteAllText(CatalogPath, catalogText);
                    Log($"catalog: {CatalogPath} {(committed == null ? "written" : "updated")} ({catalog.events.Count} events)");
                }
                else Log($"catalog: {CatalogPath} up to date ({catalog.events.Count} events)");
            }
            else Log("catalog: seeded run, the committed catalog is left as it is");
            Log($"catalog: {string.Join(" · ", r.catalog.Select(kv => kv.Key + " " + kv.Value))} · values from the code to check {r.toCheck.Count} · not tested by choice {r.notTested.Count}");

            // WP-AUTO step 2 (D-067): the game map checked against the code, and a draft made from the code alone
            var mapPath = GameMap.PathFor(ProjectRoot, b.Game);
            var map = LastMap = mapPath != null ? GameMap.Load(mapPath) : null;
            if (map != null)
            {
                var ix = LastIndex = new GameCodeIndex(b);
                var check = LastMapCheck = GameMapCheck.Run(map, ix);
                var draft = GameMapDrafter.Draft(b, facts, ix);
                var cmp = LastMapCompare = GameMapCompare.Compare(map, draft);
                File.WriteAllText(Path.Combine(outDir, "game_map_draft.json"), GameMap.ToJson(draft));
                File.WriteAllText(Path.Combine(outDir, "game_map_check.json"), Newtonsoft.Json.JsonConvert.SerializeObject(new { summary = check.Summary, check = check.rows, draft = cmp }, Newtonsoft.Json.Formatting.Indented));
                File.WriteAllText(Path.Combine(outDir, "game_map_check.md"), GameMapCompare.ToMarkdown(cmp, check));
                r.gameMap = new Dictionary<string, int> { ["entries"] = check.rows.Count, ["unresolved"] = check.Bad, ["found"] = cmp.found, ["different"] = cmp.different, ["missed"] = cmp.missed, ["extra"] = cmp.extra, ["total"] = cmp.total, ["percent"] = cmp.Percent };
                Log($"game map: {check.Summary} · {cmp.Summary} · " + string.Join(" · ", cmp.bySection.Select(kv => $"{kv.Key} {kv.Value[0]}/{kv.Value[0] + kv.Value[1] + kv.Value[2]}")));
                foreach (var x in check.rows.Where(x => !x.ok)) Log($"game map NOT FOUND {x.section} {x.id}: {x.detail}");
                // 2b: the adapter's tables from the map (a seeded run leaves the committed code as it is, like the catalog)
                if (r.seeds.Count == 0 && check.Bad == 0)
                    Log("game map code " + (GameMapCodegen.Write(ProjectRoot, map, out var gen) ? "written (commit it; the next build uses it): " : "up to date: ") + gen);
                else Log("game map code: left as it is (" + (r.seeds.Count > 0 ? "seeded run" : check.Bad + " entries not in the code") + ")");
            }
            else Log($"game map: none for {b.Game} (Automation/Projects/<Game>/game_map.json)");

            foreach (var e in r.expectations.Where(e => e.verdict != ScanVerdict.Pass))
                Log($"{e.Verdict} {e.id}{(e.known != null ? " (known " + e.known + ")" : "")} · expected {e.expected} ({e.spec} r{e.revision} {e.row}) · code {e.code} · {e.detail}");
            foreach (var c in r.controls) Log($"control {c.name}: planted {c.planted} → expected {c.expected}, got {c.actual} · {(c.matched ? "OK" : c.id == null ? "NOT RUN" : "MISMATCH")}");
            foreach (var c in r.checks) Log($"check {c.name}: {(c.ok ? "OK" : "FAIL")} · {c.detail}");
            ScanReport.Write(r, facts, outDir);
            Log($"result {r.result} · {ScanReport.SummaryLine(r)} · controls {r.counts["controlsMatched"]}/{r.counts["controls"]} · report {outDir}");
            Last = r;
            return r;
        }

        /// Game-owned files modified in the working tree: the owner's seeded bugs (never reverted by the scan).
        static List<string> Seeds()
        {
            // Invoke-UnitTests.ps1 lists them before Unity opens (the open itself rewrites some tooling files)
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-qaScanSeeds");
            if (i >= 0 && i + 1 < args.Length)
            {
                var v = args[i + 1].Trim('"');
                return v == "none" ? new List<string>() : v.Split(';').Where(x => x.Length > 0).ToList();
            }
            var s = Git("status --porcelain -- . :!Automation :!Assets/_Automation :!Assets/_Automation.meta");
            if (s == null) return new List<string> { "(git status unavailable)" };
            return s.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 3 && !l.EndsWith(".vsconfig")).Select(l => l.Substring(3)).ToList();
        }

        static string Git(string args)
        {
            try
            {
                var p = new ProcessStartInfo("git", args) { WorkingDirectory = ProjectRoot, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                using (var proc = Process.Start(p))
                {
                    var o = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(15000);
                    return proc.ExitCode == 0 ? o.Trim() : null;
                }
            }
            catch (Exception) { return null; }
        }

        static string Sha(byte[] data)
        {
            using (var h = SHA256.Create()) return string.Concat(h.ComputeHash(data).Take(6).Select(x => x.ToString("x2")));
        }

        [MenuItem("QA Automation/Code Scan/Run")]
        static void MenuRun()
        {
            LastScan = null;
            var r = Run();
            EditorUtility.RevealInFinder(Path.Combine(r.folder, "scan_report.html"));
        }

        [MenuItem("QA Automation/Code Scan/Roslyn Probe (S12)")]
        static void MenuProbe() => Log("roslyn probe: " + RoslynProbe.Run(Scan(), Bindings));
    }

    /// Spike S12 evidence: can Roslyn from the Unity install parse the game code inside the Editor? It loads the
    /// Mono build of Microsoft.CodeAnalysis by reflection (nothing is installed or copied), parses the files that
    /// hold tracking calls, and counts the sink invocations, for comparison with the scanner's own parser.
    public static class RoslynProbe
    {
        public static string Run(SourceScan scan, IScanBindings b)
        {
            var dir = Path.Combine(EditorApplication.applicationContentsPath, "MonoBleedingEdge", "lib", "mono", "4.5");
            try
            {
                var cs = Assembly.LoadFrom(Path.Combine(dir, "Microsoft.CodeAnalysis.CSharp.dll"));
                Assembly.LoadFrom(Path.Combine(dir, "Microsoft.CodeAnalysis.dll"));
                var treeType = cs.GetType("Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree", true);
                var parse = treeType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .Where(m => m.Name == "ParseText" && m.GetParameters().Length > 0 && m.GetParameters()[0].ParameterType == typeof(string))
                    .OrderBy(m => m.GetParameters().Length).First();
                var files = scan.Facts.tracking.Select(t => t.where.Substring(0, t.where.LastIndexOf(':'))).Distinct().ToList();
                int roslynSinks = 0, ourSinks = 0; var sw = Stopwatch.StartNew(); var diffs = new List<string>();
                var root = Path.GetDirectoryName(Application.dataPath);
                foreach (var file in files)
                {
                    var text = File.ReadAllText(Path.Combine(root, file));
                    var args = parse.GetParameters().Select((p, i) => i == 0 ? text : p.HasDefaultValue ? p.DefaultValue ?? (p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null) : null).ToArray();
                    var tree = parse.Invoke(null, args);
                    var rootNode = tree.GetType().GetMethod("GetRoot", new[] { typeof(CancellationToken) }).Invoke(tree, new object[] { CancellationToken.None });
                    var desc = rootNode.GetType().GetMethods().First(m => m.Name == "DescendantNodes" && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType.Name.StartsWith("Func"));
                    int n = 0;
                    foreach (var node in (IEnumerable)desc.Invoke(rootNode, new object[] { null, false }))
                    {
                        if (node.GetType().Name != "InvocationExpressionSyntax") continue;
                        var expr = node.GetType().GetProperty("Expression").GetValue(node).ToString();
                        var name = expr.Split('.').Last().Split('<')[0].Trim();
                        if (b.Sinks.ContainsKey(name)) n++;
                    }
                    int ours = scan.Index.Files.First(f => f.Path == file).Calls.Count(c => b.Sinks.ContainsKey(c.Name));
                    roslynSinks += n; ourSinks += ours;
                    if (n != ours) diffs.Add($"{Path.GetFileName(file)} roslyn {n} vs scanner {ours}");
                }
                return $"loaded Roslyn {cs.GetName().Version} from the Unity install; parsed {files.Count} tracking files in {sw.ElapsedMilliseconds} ms; sink calls: roslyn {roslynSinks}, scanner {ourSinks}"
                       + (diffs.Count == 0 ? " (agree; Roslyn parses without #if symbols, so #if blocks may differ)" : " — differ: " + string.Join("; ", diffs));
            }
            catch (Exception e)
            {
                var inner = e is TargetInvocationException t && t.InnerException != null ? t.InnerException : e;
                return "could not use Roslyn from " + dir + ": " + inner.GetType().Name + ": " + inner.Message;
            }
        }
    }
}
#endif
