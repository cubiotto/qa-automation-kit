using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace QA.Automation.SelfSuite
{
    // WP-V2 self-tests (RULES R8.2): the Live Validator's engine, report and instrument self-test, driven with inline
    // data (never the game's specs), so they run in the Editor too. Two of them are negative controls.

    static class ValPlan
    {
        // game_start / game_over in the real format, with the owner's context rule (D-029) and an S4-shaped scenario
        public const string Json = @"{ ""schema"": ""qa-spec/1.0"", ""spec"": ""tracking_plan"",
          ""events"": [
            { ""name"": ""game_start"", ""row"": ""self!A1"", ""params"": [
              { ""name"": ""ID"", ""required"": true, ""type"": ""string"", ""rule"": ""uuid"" },
              { ""name"": ""level_id"", ""required"": true, ""type"": ""string"", ""rule"": ""regex:^[0-9]+$"" },
              { ""name"": ""attempts"", ""required"": true, ""type"": ""long"", ""rule"": ""range:1.."" } ] },
            { ""name"": ""game_over"", ""row"": ""self!A2"", ""params"": [
              { ""name"": ""ID"", ""required"": true, ""type"": ""string"", ""rule"": ""uuid"" },
              { ""name"": ""level_id"", ""required"": true, ""type"": ""string"", ""rule"": ""regex:^[0-9]+$"" },
              { ""name"": ""time_spent"", ""required"": true, ""type"": ""long"", ""rule"": ""range:0.."" },
              { ""name"": ""level_abandoned"", ""required"": true, ""type"": ""long"", ""rule"": ""in:0|1"" },
              { ""name"": ""context"", ""required"": true, ""type"": ""long"", ""rule"": ""in:-1|0|1"", ""source"": ""self plan"", ""row"": ""self!H18"",
                ""conditions"": [ { ""when"": { ""param"": ""level_abandoned"", ""equals"": ""1"" }, ""then"": ""=-1"" } ] } ] } ],
          ""scenarios"": [ { ""id"": ""S4-self"", ""fixture"": ""level_N_first_play"", ""steps"": [
            { ""step"": ""1"", ""action"": ""level.load N"", ""expects"": [ { ""event"": ""game_start"", ""param"": ""attempts"", ""rule"": ""=1"", ""row"": ""self!G36"" } ] },
            { ""step"": ""2"", ""action"": ""home.back"", ""expects"": [
              { ""event"": ""game_over"", ""param"": ""level_abandoned"", ""rule"": ""=1"", ""row"": ""self!G37"" },
              { ""event"": ""game_over"", ""param"": ""context"", ""rule"": ""=-1"", ""row"": ""self!G38"" },
              { ""event"": ""game_over"", ""param"": ""ID"", ""rule"": ""=event(game_start@1).ID"", ""row"": ""self!G38b"" } ] },
            { ""step"": ""3"", ""action"": ""level.resume"", ""expects"": [ { ""event"": ""game_start"", ""param"": """", ""rule"": ""absent"", ""row"": ""self!G39"" } ] },
            { ""step"": ""4"", ""action"": ""level.win"", ""expects"": [
              { ""event"": ""game_over"", ""param"": ""ID"", ""rule"": ""=event(game_start@1).ID"", ""row"": ""self!G40"" },
              { ""event"": ""game_over"", ""param"": ""time_spent"", ""rule"": ""=elapsed(3,4)~2"", ""row"": ""self!G41"" },
              { ""event"": ""game_over"", ""param"": ""context"", ""rule"": ""=1"", ""row"": ""self!G42"" } ] } ] } ] }";

        public static TrackingPlanSpec Plan => JsonConvert.DeserializeObject<TrackingPlanSpec>(Json);
        public static ScenarioSpec S4 => Plan.scenarios[0];
        static int s_seq = 5000;

        public static CapturedEvent Ev(string name, params (string k, object v)[] ps)
        {
            var e = new CapturedEvent { Seq = ++s_seq, Name = name, Agent = "firebase-path" };
            foreach (var (k, v) in ps) e.Params[k] = v;
            return e;
        }

        public static CapturedEvent Start(string id) => Ev("game_start", ("ID", id), ("level_id", "3"), ("attempts", 1L));
        public static CapturedEvent Abandon(string id, bool withContext) =>
            withContext ? Ev("game_over", ("ID", id), ("level_id", "3"), ("time_spent", 4L), ("level_abandoned", 1L), ("context", -1L))
                        : Ev("game_over", ("ID", id), ("level_id", "3"), ("time_spent", 4L), ("level_abandoned", 1L));
        public static CapturedEvent Win(string id, long timeSpent) => Ev("game_over", ("ID", id), ("level_id", "3"), ("time_spent", timeSpent), ("level_abandoned", 0L), ("context", 1L));

        /// Runs the S4-shaped scenario up to (and including) step 3's resume; returns the engine and the game ID.
        public static ValidationEngine UpToResume(out string id)
        {
            id = Guid.NewGuid().ToString();
            var e = new ValidationEngine(Plan, S4, null);
            e.Judge(Start(id), 1, "screen.gameplay", false);
            e.Judge(Abandon(id, true), 5, "screen.home", false);
            e.Signal(ValSignal.Screen, 20, "screen.gameplay");
            return e;
        }

        public static JObject FakeEnv() => JObject.Parse(@"{ ""app"": { ""versionCode"": 0, ""obfuscated"": false }, ""device"": { ""model"": ""self"", ""class"": ""editor"" },
            ""services"": { ""firebaseIsDev"": true, ""adjustEnv"": ""sandbox"", ""iapReceiptEnv"": ""dev"", ""adMode"": ""Real"", ""iapMode"": ""Real"" } }");
    }

    [QATest("SELF-VAL-001", "Free play: a valid start and win are PASS; counts and the section 10 report are built", NeedsEnvironment = false)]
    public sealed class ValFreePlay : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var id = Guid.NewGuid().ToString();
            var e = new ValidationEngine(ValPlan.Plan, null, null);
            ctx.Step("judge a valid game_start and a valid win game_over");
            var a = e.Judge(ValPlan.Start(id), 1, "screen.gameplay", false);
            var b = e.Judge(ValPlan.Win(id, 30), 31, "popup.win", false);
            ctx.Assert.Equal("PASS", a.verdict, "game_start verdict: " + string.Join("; ", a.checks.Where(k => k.verdict != "PASS")), "self plan");
            ctx.Assert.Equal("PASS", b.verdict, "game_over verdict: " + string.Join("; ", b.checks.Where(k => k.verdict != "PASS")), "self plan");
            ctx.Step("an event not in the plan is UNEXPECTED, and a planted row isn't counted");
            var u = e.Judge(ValPlan.Ev("level_up", ("n", 1L)), 40, "screen.home", false);
            ctx.Assert.Equal("UNEXPECTED", u.verdict, "verdict of an event not in the plan", "RULES R15.6");
            var planted = ValPlan.Abandon(id, false); planted.Params[QAValidator.PlantedParam] = QAValidator.LivePlant;
            var p = e.Judge(planted, 41, "screen.home", true);
            ctx.Assert.True(p.planted && p.verdict == "FAIL" && !p.@params.ContainsKey(QAValidator.PlantedParam), "planted row judged FAIL without its marker", "qa.val.plant");
            e.Finish(50);
            var c = e.Counts();
            ctx.Assert.True(c.fail == 0 && c.pass == 8 && c.unexpected == 1 && c.notSeen == 0 && e.Result == "PASS", "counts after finish: " + c, "ValidationEngine.Counts");
            ctx.Step("build the report module and summary card");
            var session = new ValSessionData { runId = "selftest_val", startedUtc = DateTime.UtcNow.ToString("o"), specs = new List<Dictionary<string, string>>() };
            var report = new ValidationReport(session, e);
            var run = new RunRecord { runId = "selftest_val", suite = "VAL", mode = "manual", startedUtc = session.startedUtc, result = e.Result };
            var m = report.Module(run);
            ctx.Assert.Equal(4, ((JArray)m["tracking"]).Count, "module.tracking rows", "REPORT_FORMATS §10");
            foreach (var key in new[] { "specs", "scenario", "steps", "notSeen", "unexpected", "unlocks", "iap", "selfTest" })
                ctx.Assert.True(m.ContainsKey(key), "module has '" + key + "'", "REPORT_FORMATS §10");
            var card = report.SummaryCard(run, ValPlan.FakeEnv());
            ctx.Assert.True(card.StartsWith("# Live Check: no problems") && card.Contains("checks passed") && card.Contains("Free play"), "summary card: " + card.Split('\n')[0], "REPORT_FORMATS §10");
            ctx.Assert.True(!string.IsNullOrEmpty(report.Html(run)), "report html", "REPORT_FORMATS §10");
            yield break;
        }
    }

    [QATest("SELF-VAL-002", "Control: an abandon game_over without context is judged FAIL live (as F-026)", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class ValAbandonFails : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var id = Guid.NewGuid().ToString();
            var e = new ValidationEngine(ValPlan.Plan, null, null);
            ctx.Step("judge a game_start, then an abandon that leaves context out");
            e.Judge(ValPlan.Start(id), 1, "screen.gameplay", false);
            var row = e.Judge(ValPlan.Abandon(id, false), 6, "screen.home", false);
            QALog.Info("test", $"SELF-VAL-002 row: #{row.seq} {row.@event} {row.verdict}: {string.Join("; ", row.checks.Where(k => k.verdict == "FAIL"))}");
            ctx.Assert.Equal("PASS", e.Result, "session result (" + string.Join("; ", row.checks.Where(k => k.verdict == "FAIL")) + ")", "planted: context must be -1 when level_abandoned = 1");
            yield break;
        }
    }

    [QATest("SELF-VAL-003", "Scenario: steps advance, event refs cross steps, elapsed uses step times", NeedsEnvironment = false)]
    public sealed class ValScenario : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("steps 1 to 3: start, abandon with context -1, resume (gameplay appears at t=20)");
            var e = ValPlan.UpToResume(out var id);
            ctx.Assert.Equal("3", e.CurrentStep?.step, "current step after the abandon", "scenario rules");
            ctx.Assert.Equal("gameplay appeared", e.CurrentStep?.anchorHow, "step 3 time taken from", "scenario rules");
            ctx.Assert.Equal(0, e.Counts().fail, "fails after step 2: " + e.Counts(), "S4 steps 1-2");
            ctx.Step("step 4: win at t=50 with time_spent 30 (= 50 - 20)");
            var win = e.Judge(ValPlan.Win(id, 30), 50, "popup.win", false);
            ctx.Assert.Equal("4", win.step, "the win is judged in step", "scenario rules");
            ctx.Assert.Equal("PASS", win.verdict, "win verdict: " + string.Join("; ", win.checks.Where(k => k.verdict != "PASS")), "self!G40-G42");
            ctx.Assert.True(win.checks.Any(k => k.rule == "=elapsed(3,4)~2" && k.verdict == "PASS"), "elapsed(3,4) checked and PASS", "self!G41");
            ctx.Assert.True(e.Steps.All(s => s.status == "done") && e.CurrentStep == null, "all steps done", "scenario rules");
            ctx.Assert.True(e.Steps[2].checks.Any(k => k.rule == "absent" && k.verdict == "PASS"), "step 3 'no game_start' PASS at close", "self!G39");
            e.Finish(60);
            ctx.Assert.True(e.Result == "PASS" && e.NotSeen.Count == 0, "result and NOT SEEN: " + e.Counts(), "ValidationEngine");
            ctx.Step("the same with time_spent 40 must fail the elapsed check");
            var e2 = ValPlan.UpToResume(out var id2);
            var bad = e2.Judge(ValPlan.Win(id2, 40), 50, "popup.win", false);
            ctx.Assert.True(bad.checks.Any(k => k.rule == "=elapsed(3,4)~2" && k.verdict == "FAIL"), "elapsed(3,4) FAIL for 40 s", "self!G41");
            ctx.Step("a scenario ended early lists the missing steps as NOT SEEN");
            var e3 = new ValidationEngine(ValPlan.Plan, ValPlan.S4, null);
            e3.Judge(ValPlan.Start(Guid.NewGuid().ToString()), 1, "screen.gameplay", false);
            e3.Finish(10);
            ctx.Assert.True(e3.NotSeen.Count >= 6, $"NOT SEEN after stopping at step 2: {e3.NotSeen.Count}", "RULES R15.6");
            yield break;
        }
    }

    [QATest("SELF-VAL-004", "Control: a game_start inside an 'absent' scenario step is judged FAIL", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class ValAbsentStepFails : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("steps 1 to 2, then a new game_start during step 3 (resume must not start a game)");
            var e = ValPlan.UpToResume(out _);
            var row = e.Judge(ValPlan.Start(Guid.NewGuid().ToString()), 21, "screen.gameplay", false);
            QALog.Info("test", $"SELF-VAL-004 row: #{row.seq} {row.@event} {row.verdict} step {row.step}");
            ctx.Assert.Equal("PASS", e.Result, "session result (" + string.Join("; ", row.checks.Where(k => k.verdict == "FAIL")) + ")", "planted: step 3 expects no game_start");
            yield break;
        }
    }

    [QATest("SELF-VAL-005", "The instrument self-test refuses to start without a plant path or a failing control, and passes with both", NeedsEnvironment = false)]
    public sealed class ValInstrumentSelfTest : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var probe = new EventProbe { LogEachEvent = false };
            bool Plant(string name, Dictionary<string, object> ps)
            {
                var e = new CapturedEvent { T = Time.realtimeSinceStartup, Agent = "firebase-path", Name = name };
                foreach (var kv in ps) e.Params[kv.Key] = QAProbes.ToFirebaseValue(kv.Value);
                probe.Add(e);
                return true;
            }
            var ok = new[] { ("fake", (Func<ProbeRecord>)(() => new ProbeRecord { name = "fake", selfTest = "PASS", detail = "fake instrument" })) };
            ValSelfTest r = null;

            ctx.Step("no plant path");
            yield return ValidatorSelfTest.Run(ValPlan.Plan, null, ok, probe, null, x => r = x);
            ctx.Assert.True(r != null && !r.Ok && r.Reason.StartsWith("plant path"), "refused without a plant path: " + r, "RULES R15.11");

            ctx.Step("a plan whose control can't fail (no required param)");
            var soft = ValPlan.Plan; foreach (var ev in soft.events) foreach (var p in ev.@params) p.required = false;
            r = null;
            yield return ValidatorSelfTest.Run(soft, Plant, ok, probe, null, x => r = x);
            ctx.Assert.True(r != null && !r.Ok && r.Reason.StartsWith("judge control"), "refused with a control that can't fail: " + r, "RULES R8.2");

            ctx.Step("a failing instrument");
            r = null;
            yield return ValidatorSelfTest.Run(ValPlan.Plan, Plant, new[] { ("recorders", (Func<ProbeRecord>)(() => new ProbeRecord { selfTest = "FAIL", detail = "not installed" })) }, probe, null, x => r = x);
            ctx.Assert.True(r != null && !r.Ok && r.Reason.StartsWith("recorders"), "refused with a failing instrument: " + r, "RULES R15.11");

            ctx.Step("a plant path that never delivers (3 s)");
            r = null;
            yield return ValidatorSelfTest.Run(ValPlan.Plan, (n, p) => true, ok, probe, null, x => r = x);
            ctx.Assert.True(r != null && !r.Ok && r.Reason.StartsWith("capture"), "refused when the planted event isn't captured: " + r, "RULES R15.11");

            ctx.Step("everything in place");
            r = null;
            yield return ValidatorSelfTest.Run(ValPlan.Plan, Plant, ok, probe, null, x => r = x);
            ctx.Assert.True(r != null && r.Ok && r.Checks.Any(c => c.name == "judge" && c.selfTest == "PASS"), "self-test passes: " + r, "RULES R15.11");
            ctx.Assert.True(probe.Last(10).Where(EventValidator.IsJudged).Count() == 0, "planted events are never judged as game events", "EventValidator.IsJudged");
        }
    }

    [QATest("SELF-VAL-006", "Journal round trip: a saved and restored session keeps its rows, step and event refs", NeedsEnvironment = false)]
    public sealed class ValJournalRoundTrip : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("run steps 1 to 3, save the engine state as the journal does");
            var e = ValPlan.UpToResume(out var id);
            var text = JsonConvert.SerializeObject(new ValSessionData { runId = "selftest", engine = e.Save() }, Formatting.Indented);
            ctx.Step("restore it into a new engine (as after a relaunch) and finish the scenario");
            var back = JsonConvert.DeserializeObject<ValSessionData>(text);
            var e2 = new ValidationEngine(ValPlan.Plan, ValPlan.S4, null);
            e2.Restore(back.engine);
            ctx.Assert.Equal(e.Rows.Count, e2.Rows.Count, "rows after restore", "RULES R15.10");
            ctx.Assert.Equal("3", e2.CurrentStep?.step, "current step after restore", "RULES R15.10");
            var win = e2.Judge(ValPlan.Win(id, 30), 50, "popup.win", false);
            ctx.Assert.Equal("PASS", win.verdict, "win after restore (event ref to step 1, elapsed from step 3): " + string.Join("; ", win.checks.Where(k => k.verdict != "PASS")), "RULES R15.10");
            yield break;
        }
    }
}
