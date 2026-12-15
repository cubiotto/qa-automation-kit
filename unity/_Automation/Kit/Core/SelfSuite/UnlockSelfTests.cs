using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace QA.Automation.SelfSuite
{
    // WP-V4 self-tests (RULES R8.2): the unlock checkpoints driven by a fake probe and an inline spec (never the game's),
    // so they run in the Editor too. SELF-VAL-009 and -010 are negative controls.

    sealed class FakeUnlockProbe : IUnlockProbe
    {
        public int Level { get; set; } = 1;
        public bool GameplayShown { get; set; } = true;
        public readonly Dictionary<string, UnlockFact> Facts = new Dictionary<string, UnlockFact>();
        public IReadOnlyList<string> Features => Facts.Keys.ToList();
        public IReadOnlyList<string> FeaturesAt(string checkpoint, string screen) =>
            checkpoint == "level.change" ? new[] { "ads.interstitial" } :
            checkpoint == "screen.change" ? (screen == "screen.gameplay" ? new[] { "booster.hint", "guide.rules" } : new string[0]) :
            new[] { "booster.hint", "guide.rules", "tut.booster_hint" };
        public UnlockFact Read(string feature, string checkpoint) => Facts.TryGetValue(feature, out var f) ? Copy(f) : null;
        public string Constant(string feature) => feature == "booster.hint" ? "Self.LEVEL_UNLOCK_HINT" : null;
        static UnlockFact Copy(UnlockFact f) => new UnlockFact
        {
            Feature = f.Feature, Code = f.Code, CodeHow = f.CodeHow, Screen = f.Screen, ScreenHow = f.ScreenHow, CodeLabel = f.CodeLabel, ScreenLabel = f.ScreenLabel,
            DoneBefore = f.DoneBefore, Skip = f.Skip, WaitSec = f.WaitSec, OnTimeout = f.OnTimeout,
        };

        public void Booster(string code, string screen, string label = "LEVEL 3", string skip = null, double wait = 0) =>
            Facts["booster.hint"] = new UnlockFact { Feature = "booster.hint", Code = code, Screen = screen, CodeLabel = label, ScreenLabel = screen == "locked" ? label : null,
                                                     CodeHow = "self code", ScreenHow = "self screen", Skip = skip, WaitSec = wait };
        public void Guide(string state) => Facts["guide.rules"] = new UnlockFact { Feature = "guide.rules", Code = state, Screen = state };
        public void Tutorial(string code, string screen, bool doneBefore) =>
            Facts["tut.booster_hint"] = new UnlockFact { Feature = "tut.booster_hint", Code = code, Screen = screen, DoneBefore = doneBefore };
        public void Interstitial(string code) => Facts["ads.interstitial"] = new UnlockFact { Feature = "ads.interstitial", Code = code, Screen = null, ScreenHow = "ad SDK" };
    }

    static class UnlockSelf
    {
        public const string Json = @"{ ""schema"": ""qa-spec/1.0"", ""spec"": ""unlock_flow"", ""revision"": 4, ""unlocks"": [
          { ""feature"": ""booster.hint"", ""unlockLevel"": 3, ""before"": ""locked"", ""after"": ""usable"", ""lockedLabel"": ""LEVEL 3"", ""tutorial"": ""tut.booster_hint"", ""source"": ""self"", ""row"": ""self!A2"" },
          { ""feature"": ""guide.rules"", ""unlockLevel"": 2, ""untilLevel"": 5, ""before"": ""hidden"", ""after"": ""shown"", ""source"": ""self"", ""row"": ""self!A6"" },
          { ""feature"": ""ads.interstitial"", ""unlockLevel"": 6, ""before"": ""none"", ""after"": ""shown"", ""source"": ""self"", ""row"": ""self!A5"" } ] }";
        public static UnlockFlowSpec Spec => JsonConvert.DeserializeObject<UnlockFlowSpec>(Json);
        public static string Rows(IEnumerable<ValUnlockRow> rows) => string.Join(" | ", rows.Select(r => $"{r.feature} {r.verdict}"));
    }

    [QATest("SELF-VAL-008", "Unlock checkpoints: expected, code and screen compared; labels, tutorials once, skip, wait, level change, journal", NeedsEnvironment = false)]
    public sealed class ValUnlockCheckpoints : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var p = new FakeUnlockProbe();
            var e = new UnlockCheckpoints(UnlockSelf.Spec, p);

            ctx.Step("level 2, entering gameplay: the hint is locked with 'LEVEL 3', the rules guide is shown");
            p.Level = 2; p.Booster("locked", "locked"); p.Guide("shown"); p.Tutorial("none", "none", false);
            var rows = e.Checkpoint("gameplay.enter", 10, 2, "screen.gameplay");
            ctx.Assert.Equal("booster.hint PASS | booster.hint.label PASS | guide.rules PASS", UnlockSelf.Rows(rows), "rows at level 2 (no tutorial row away from its level)", "SIGNATURE_INDEX 3.6");
            ctx.Assert.True(rows.All(r => r.revision == 4 && r.row != null), "rows carry the spec row and revision", "REPORT_FORMATS 10.4");

            ctx.Step("level 3: the hint is usable and its tutorial shows the first time");
            p.Level = 3; p.Booster("usable", "usable"); p.Tutorial("shown", "shown", false);
            rows = e.Checkpoint("gameplay.enter", 60, 3, "popup.tutorial");
            ctx.Assert.Equal("booster.hint PASS | guide.rules PASS | tut.booster_hint PASS", UnlockSelf.Rows(rows), "rows at level 3", "unlock_flow self!A2");
            ctx.Assert.Equal("shown", rows.Last().expected, "tutorial expected the first time", "RULES R15.8");

            ctx.Step("level 3 again: the tutorial was done before, so it must not show (it doesn't)");
            p.Tutorial("none", "none", true);
            rows = e.Checkpoint("gameplay.enter", 90, 3, "screen.gameplay");
            ctx.Assert.True(rows.Any(r => r.feature == "tut.booster_hint" && r.expected == "none" && r.verdict == "PASS"), "tutorial row the second time: " + UnlockSelf.Rows(rows), "a tutorial shows once");

            ctx.Step("back on gameplay from a popup: nothing changed, no row; the guide hides, one row");
            ctx.Assert.Equal(0, e.Checkpoint("screen.change", 95, 3, "screen.gameplay").Count, "rows when nothing changed", "SIGNATURE_INDEX 3.6");
            p.Guide("hidden");
            rows = e.Checkpoint("screen.change", 96, 3, "screen.gameplay");
            ctx.Assert.Equal("guide.rules FAIL", UnlockSelf.Rows(rows), "the guide hidden on level 3 (spec: shown on 2-5)", "unlock_flow self!A6");

            ctx.Step("a skip reason makes SKIPPED; a screen still moving is PENDING, then settles");
            p.Guide("shown");
            p.Booster("usable", "usable", skip: "self skip");
            rows = e.Checkpoint("screen.change", 100, 3, "screen.gameplay");
            ctx.Assert.True(rows.Any(r => r.feature == "booster.hint" && r.verdict == "SKIPPED" && r.detail == "self skip"), "skipped row: " + UnlockSelf.Rows(rows), "UnlockJudge");
            p.Booster("usable", "locked", wait: 2);
            var pending = e.Checkpoint("screen.change", 110, 3, "screen.gameplay").First(r => r.feature == "booster.hint");
            ctx.Assert.True(pending.verdict == "PENDING" && pending.deadline == 112, "code usable, screen still locked within the wait: " + pending.verdict, "UnlockFact.WaitSec");
            p.Booster("usable", "usable", wait: 2);
            var settled = e.Tick(111);
            ctx.Assert.True(settled.Count == 1 && settled[0].verdict == "PASS" && pending.deadline == null, "settled within the wait: " + UnlockSelf.Rows(settled), "UnlockCheckpoints.Tick");

            ctx.Step("level 6 after a win: the interstitial is eligible (judged on the code, not a Unity screen)");
            p.Interstitial("shown");
            rows = e.Checkpoint("level.change", 150, 6, "popup.win");
            ctx.Assert.True(rows.Count == 1 && rows[0].verdict == "PASS" && rows[0].screen == null, "interstitial row: " + UnlockSelf.Rows(rows) + " " + rows.FirstOrDefault()?.detail, "unlock_flow self!A5");

            ctx.Step("a planted row is FAIL and isn't counted");
            p.Booster("usable", "usable");
            var planted = e.Plant(160, 6, "booster.hint");
            ctx.Assert.True(planted.planted && planted.verdict == "FAIL", "planted: " + planted, "qa.val.unlock.plant");

            ctx.Step("finish, counts, journal round trip and the report module");
            e.Finish(200);
            var c = e.Counts();
            ctx.Assert.True(c.pass == 13 && c.fail == 1 && c.skipped == 1 && c.pending == 0 && e.Result == "FAIL", "counts: " + $"pass {c.pass} fail {c.fail} skipped {c.skipped} pending {c.pending} notSeen {c.notSeen}", "UnlockCheckpoints.Counts");
            var json = JsonConvert.SerializeObject(e.Save());
            var back = new UnlockCheckpoints(UnlockSelf.Spec, p); back.Restore(JsonConvert.DeserializeObject<UnlockEngineState>(json));
            ctx.Assert.True(back.Rows.Count == e.Rows.Count && back.Counts().pass == c.pass && back.Rows.Last().planted, "restored rows " + back.Rows.Count, "journal");
            var session = new ValSessionData { runId = "selftest_unlock", startedUtc = DateTime.UtcNow.ToString("o"), unlocks = e.Save() };
            var report = new ValidationReport(session, new ValidationEngine(ValPlan.Plan, null, null));
            var run = new RunRecord { runId = "selftest_unlock", suite = "VAL", mode = "manual", startedUtc = session.startedUtc, result = "FAIL" };
            var m = report.Module(run);
            ctx.Assert.Equal(e.Rows.Count, ((JArray)m["unlocks"]).Count, "module.unlocks rows", "REPORT_FORMATS 10.2");
            ctx.Assert.True(report.SummaryCard(run, ValPlan.FakeEnv()).Contains("Feature unlocks:") && report.Html(run).Contains("10.2 Unlock checkpoints"), "card line and html section", "REPORT_FORMATS 10.2");
            ctx.Assert.Equal(1, (int)report.Counts(run)["unlocks"]["fail"], "counts.unlocks.fail (the planted row isn't counted)", "REPORT_FORMATS 10");
            yield break;
        }
    }

    [QATest("SELF-VAL-009", "Control: the code says usable but the screen shows the lock: FAIL", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class ValUnlockScreenMismatch : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var p = new FakeUnlockProbe { Level = 4 };
            p.Booster("usable", "locked"); p.Guide("shown"); p.Tutorial("none", "none", true);
            var e = new UnlockCheckpoints(UnlockSelf.Spec, p);
            ctx.Step("level 4: code usable, screen locked");
            var rows = e.Checkpoint("gameplay.enter", 5, 4, "screen.gameplay");
            QALog.Info("test", "SELF-VAL-009 rows: " + string.Join(" | ", rows.Select(r => r.ToString())));
            ctx.Assert.Equal("PASS", e.Result, "unlock result (" + UnlockSelf.Rows(rows) + ")", "planted: code and screen disagree");
            yield break;
        }
    }

    [QATest("SELF-VAL-010", "Control: a seeded unlock level (the code locks at level 3, label LEVEL 4): FAIL", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class ValUnlockSeededLevel : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var p = new FakeUnlockProbe { Level = 3 };
            p.Booster("locked", "locked", label: "LEVEL 4"); p.Guide("shown"); p.Tutorial("none", "none", true);
            var e = new UnlockCheckpoints(UnlockSelf.Spec, p);
            ctx.Step("level 3 with the hint constant seeded to 4: code and screen agree on a lock the spec doesn't expect");
            var rows = e.Checkpoint("gameplay.enter", 5, 3, "screen.gameplay");
            QALog.Info("test", "SELF-VAL-010 rows: " + string.Join(" | ", rows.Select(r => r.ToString())));
            ctx.Assert.Equal("PASS", e.Result, "unlock result (" + UnlockSelf.Rows(rows) + ")", "planted: unlock level 3 -> 4");
            yield break;
        }
    }
}
