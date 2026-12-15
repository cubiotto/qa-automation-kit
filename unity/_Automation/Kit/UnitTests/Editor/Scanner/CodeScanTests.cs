#if QA_AUTOMATION
using System.Linq;
using NUnit.Framework;
using PropertyAttribute = NUnit.Framework.PropertyAttribute;

namespace QA.Automation.UnitTests.Scanner
{
    /// The Code Scanner as unit tests (RULES R16.2, R16.6): Invoke-UnitTests.ps1 and Invoke-CodeScan.ps1 run them
    /// in batchmode before any build. The game code is only read, never changed (R16.3).
    public sealed class CodeScanTests
    {
        static ScanResult Result => CodeScanner.Last ?? CodeScanner.Run();

        [Test, Category("Edit")]
        [Property("Id", "UNIT-SCAN-001"), Property("Expectation", "every row of tracking_plan, unlock_flow and iap_spec")]
        public void CodeFactsMatchTheExpectations()
        {
            var r = Result;
            var broken = r.checks.Where(c => !c.ok).Select(c => $"instrument check '{c.name}' failed: {c.detail}");
            var disagree = r.expectations.Where(e => e.verdict != ScanVerdict.Pass && e.known == null)
                .Select(e => $"{e.Verdict} {e.what}: expected {e.expected} ({e.spec} r{e.revision} {e.row}) but the code: {e.code}{(e.detail != null ? " — " + e.detail : "")}");
            var problems = broken.Concat(disagree).ToList();
            Assert.IsEmpty(problems, $"{ScanReport.SummaryLine(r)}\n{string.Join("\n", problems)}\nreport: {r.folder}");
        }

        /// WP-PICK (D-063, SIGNATURE_INDEX section 11): the event catalog lists what the code sends, says honestly which
        /// events never run, and pre-fills only values the code makes obvious. The committed copy (baked into test
        /// builds, D-064) is this scan's. Kit 0.2.0: only what holds for any game is checked here; a game's own catalog
        /// facts (which events are sent, unused or patterns) are that game's test (Dino Doku: UNIT-SCAN-003).
        [Test, Category("Edit")]
        [Property("Id", "UNIT-SCAN-002"), Property("Expectation", "the event catalog = the game code's tracking sites")]
        public void EventCatalogListsTheCode()
        {
            var r = Result; var c = CodeScanner.LastCatalog; var facts = CodeScanner.Scan().Facts;
            var problems = new System.Collections.Generic.List<string>();
            void Expect(bool ok, string what) { if (!ok) problems.Add(what); }

            Expect(c.events.Sum(e => e.sites.Count) == facts.tracking.Count(t => t.@event != null || t.pattern != null), $"every tracking site listed: {c.events.Sum(e => e.sites.Count)} in the catalog, {facts.tracking.Count} in the code");
            Expect(c.events.All(e => e.status == "sent" || e.status == "no-caller" || e.status == "unused"), "every event says sent, no-caller or unused: " + string.Join(", ", c.events.Where(e => e.status != "sent" && e.status != "no-caller" && e.status != "unused").Select(e => e.name + " " + e.status)));
            Expect(c.events.All(e => e.prefill?["params"] is Newtonsoft.Json.Linq.JArray ps && ps.All(p => (bool?)p["checkByHand"] == true && ((string)p["source"]).StartsWith("code@" + c.gameCommit + " "))),
                   "every pre-filled value is marked check by hand, with source code@<commit> <file:line>");
            if (r.seeds.Count == 0)
                Expect(System.IO.File.Exists(CodeScanner.CatalogPath) && System.IO.File.ReadAllText(CodeScanner.CatalogPath).Replace("\r\n", "\n") == EventCatalogBuilder.ToJson(c),
                       "the committed catalog (Configs/Catalog/event_catalog.json) is this scan's: commit it so the next test build bakes it");
            UnityEngine.Debug.Log($"[QA][scan] UNIT-SCAN-002: catalog {c.events.Count} events ({string.Join(", ", c.events.GroupBy(e => e.status).Select(g => g.Key + " " + g.Count()))}), {problems.Count} problem(s)");
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        /// WP-AUTO step 2 (D-067, SIGNATURE_INDEX section 13): every entry of the game map exists in the code: types,
        /// member paths, methods, constants and GameObject paths. A map that points at nothing would make a broken adapter.
        [Test, Category("Edit")]
        [Property("Id", "UNIT-MAP-001"), Property("Expectation", "every entry of Automation/Projects/<Game>/game_map.json")]
        public void GameMapEntriesExistInTheCode()
        {
            var r = Result; var check = CodeScanner.LastMapCheck;
            Assert.IsNotNull(check, "no game map for " + CodeScanner.Bindings.Game + " (Automation/Projects/<Game>/game_map.json)");
            UnityEngine.Debug.Log($"[QA][scan] UNIT-MAP-001: {check.Summary}; {CodeScanner.LastMapCompare?.Summary}");
            Assert.IsEmpty(check.rows.Where(x => !x.ok).Select(x => $"{x.section} {x.id}: {x.detail}").ToList(), check.Summary + "\nreport: " + r.folder + "/game_map_check.md");
        }

        /// WP-AUTO step 2b (SIGNATURE_INDEX 13.1): the committed adapter tables are the game map's, so the next build
        /// carries what the map says (commit both together).
        [Test, Category("Edit")]
        [Property("Id", "UNIT-MAP-002"), Property("Expectation", "<Game>/Adapter/Generated/<Game>GameMap.g.cs = the game map")]
        public void GeneratedAdapterTablesMatchTheMap()
        {
            var r = Result; var map = CodeScanner.LastMap;
            Assert.IsNotNull(map, "no game map");
            var path = GameMapCodegen.PathFor(System.IO.Path.GetDirectoryName(UnityEngine.Application.dataPath), map);
            var committed = System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path).Replace("\r\n", "\n") : null;
            UnityEngine.Debug.Log($"[QA][scan] UNIT-MAP-002: {path} {(committed == GameMapCodegen.Generate(map) ? "matches" : "differs from")} the map");
            Assert.AreEqual(GameMapCodegen.Generate(map), committed, "the generated adapter tables are not the map's: Run code checks to rewrite them, then commit");
        }

        /// The action a map control plants on (kit 0.2.0: any game): the Play button (roles.play), else the map's first
        /// action. A map with no action has nothing to plant on: the control says so (Ignored, never a pass).
        static MapAction PlantTarget(GameMap map)
        {
            var a = map.actions.FirstOrDefault(x => map.roles != null && x.id == map.roles.play) ?? map.actions.FirstOrDefault(x => !string.IsNullOrEmpty(x.path));
            if (a == null) Assert.Ignore("nothing to plant on: the game map has no action with a button path yet");
            return a;
        }

        /// Negative control (R8.2): a planted map change (a button moved) must make the generated tables differ.
        [Test, Category("Edit"), Category("QA.Control")]
        [Property("Id", "UNIT-MAP-902"), Property("Expectation", "planted: game map Play action's path changed, generated code unchanged")]
        public void ControlGeneratedTablesFollowTheMap()
        {
            var r = Result;
            var root = System.IO.Path.GetDirectoryName(UnityEngine.Application.dataPath);
            var planted = GameMap.Load(GameMap.PathFor(root, CodeScanner.Bindings.Game));
            var a = PlantTarget(planted); a.path = "BG/Planted";
            var path = GameMapCodegen.PathFor(root, planted);
            var committed = System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path).Replace("\r\n", "\n") : null;
            UnityEngine.Debug.Log($"[QA][scan] UNIT-MAP-902: planted {a.id} path BG/Planted");
            Assert.AreEqual(GameMapCodegen.Generate(planted), committed, "planted: the map changed, so the generated code must differ");
        }

        /// Negative control (R8.2): the same map with one button path planted wrong must not pass.
        [Test, Category("Edit"), Category("QA.Control")]
        [Property("Id", "UNIT-MAP-901"), Property("Expectation", "planted: game map Play action with a wrong button path")]
        public void ControlGameMapWrongPathFails()
        {
            var r = Result; var map = CodeScanner.LastMap;
            Assert.IsNotNull(map, "no game map");
            var planted = GameMap.Load(GameMap.PathFor(System.IO.Path.GetDirectoryName(UnityEngine.Application.dataPath), CodeScanner.Bindings.Game));
            var a = PlantTarget(planted); a.path = a.path + "_Planted";
            var check = GameMapCheck.Run(planted, CodeScanner.LastIndex);
            UnityEngine.Debug.Log($"[QA][scan] UNIT-MAP-901: planted {a.id} {a.path} → {check.Summary}");
            Assert.AreEqual(0, check.Bad, check.Summary);
        }

        /// Negative control (R8.2): the unused-code list decides which events never run. Kit 0.2.0 (any game): planted,
        /// the files of the first event the code sends are listed as unused code; that event must still be listed as sent.
        [Test, Category("Edit"), Category("QA.Control")]
        [Property("Id", "UNIT-SCAN-902"), Property("Expectation", "planted: a sent event's files listed as unused code")]
        public void ControlCatalogFollowsUnusedCode()
        {
            var scan = CodeScanner.Scan(); var b = CodeScanner.Bindings;
            var real = EventCatalogBuilder.Build(scan, b, CodeScanner.GameCommit());
            var sent = real.events.FirstOrDefault(e => e.status == "sent" && e.sites.Count > 0);
            if (sent == null) Assert.Ignore("nothing to plant on: the catalog has no sent event (no tracking sink in the scanner bindings yet?)");
            var files = sent.sites.Select(s => { var i = (s.where ?? "").LastIndexOf(':'); return i > 0 ? s.where.Substring(0, i) : s.where; }).Distinct().ToList();
            var planted = EventCatalogBuilder.Build(scan, b.UnusedCode.Concat(files).ToList(), b.Game, CodeScanner.GameCommit());
            var ev = planted.events.FirstOrDefault(e => e.name == sent.name);
            UnityEngine.Debug.Log($"[QA][scan] UNIT-SCAN-902: planted {string.Join(", ", files)} as unused code → {sent.name} {ev?.status}");
            Assert.AreEqual("sent", ev?.status, $"{sent.name} is sent by the game ({string.Join(", ", files)})");
        }

        /// Negative control (R8.2): an unlock level planted one higher than the code must not pass. Kit 0.2.0 (any game):
        /// the first unlock_flow row the code passes.
        [Test, Category("Edit"), Category("QA.Control")]
        [Property("Id", "UNIT-SCAN-901"), Property("Expectation", "planted: the first passing unlock_flow row, unlockLevel + 1")]
        public void ControlPlantedUnlockLevelFails()
        {
            var scan = CodeScanner.Scan();
            var unlock = Result.expectations.FirstOrDefault(e => e.kind == "unlock" && e.verdict == ScanVerdict.Pass && e.id != null && e.id.StartsWith("unlock_flow:", System.StringComparison.Ordinal));
            if (unlock == null) Assert.Ignore("nothing to plant on: no unlock_flow row passes in the code (no unlocks in the expected results, or no unlock binding yet)");
            var row = ScanControls.PlantedUnlock(scan, CodeScanner.LastSpecs ?? CodeScanner.LoadSpecs(), CodeScanner.Bindings, unlock.id.Substring("unlock_flow:".Length), 1);
            UnityEngine.Debug.Log($"[QA][scan] UNIT-SCAN-901: planted {row.expected} → {row.Verdict} ({row.detail})");
            Assert.AreEqual(ScanVerdict.Pass, row.verdict, $"{row.what}: expected {row.expected} but the code: {row.code} — {row.detail}");
        }
    }
}
#endif
