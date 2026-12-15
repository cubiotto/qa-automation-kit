using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using QA.Automation.Suites.Tracking;

namespace QA.Automation.SelfSuite
{
    // WP-AUTO step 3c self-tests (D-070, SIGNATURE_INDEX section 14.2): the TRK template's logic on the inline plan of
    // ValidatorSelfTests (never the game's), so they run in the Editor too.

    static class TrkSelf
    {
        /// The inline plan plus an S1-shaped test case (start, win) and one that needs leaving the level.
        public static TrackingPlanSpec Plan()
        {
            var plan = ValPlan.Plan;
            plan.scenarios.Add(new ScenarioSpec { id = "S1-self", title = "Win a level in one go", fixture = "level_N_first_play", steps = new List<ScenarioStep>
            {
                new ScenarioStep { step = "1", action = "level.load N", expects = new List<ScenarioExpect> { new ScenarioExpect { @event = "game_start", param = "attempts", rule = "=1", row = "self!S1a" } } },
                new ScenarioStep { step = "2", action = "level.win", expects = new List<ScenarioExpect>
                {
                    new ScenarioExpect { @event = "game_over", param = "ID", rule = "=event(game_start@1).ID", row = "self!S1b" },
                    new ScenarioExpect { @event = "game_over", param = "context", rule = "=1", row = "self!S1c" },
                    new ScenarioExpect { @event = "game_start", param = "", rule = "absent", row = "self!S1d" },
                } },
            } });
            return plan;
        }

        public static ScenarioSpec Case(TrackingPlanSpec plan, string id) => plan.scenarios.First(s => s.id == id);
        public static string Words(List<(string what, string expected, string actual, string source)> p) => string.Join(" | ", p.Select(x => $"{x.what}: {x.expected} / {x.actual}"));
    }

    [QATest("SELF-TRK-001", "Tracking: which test cases run automatically, the level they play, the planted rule (a copy)", NeedsEnvironment = false)]
    public sealed class TrkCases : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var plan = TrkSelf.Plan();
            ctx.Step("a start-and-win case runs; one that leaves the level runs too since step 3e");
            ctx.Assert.Equal(null, TrackingPlay.NotRunnable(TrkSelf.Case(plan, "S1-self")), "S1-shaped case runnable", "D-070 (5)");
            ctx.Assert.Equal(null, TrackingPlay.NotRunnable(TrkSelf.Case(plan, "S4-self")), "S4-shaped case runnable (Back to Home, resume)", "step 3e (D-074)");
            ctx.Assert.True(TrackingPlay.NotRunnable(new ScenarioSpec { id = "x", steps = new List<ScenarioStep> { new ScenarioStep { step = "1", action = "app.unfocus" } } })?.Contains("not by starting a level") == true, "a case that doesn't start a level", "TrackingPlay.NotRunnable");
            ctx.Step("the level: \"N\" plays level 1, a number plays that level");
            ctx.Assert.Equal(1, TrackingPlay.LevelOf(TrkSelf.Case(plan, "S1-self")), "level of level.load N", "D-070 (2)");
            ctx.Assert.Equal(7, TrackingPlay.LevelOf(new ScenarioSpec { steps = new List<ScenarioStep> { new ScenarioStep { action = "level.load 7" } } }), "level of level.load 7", "TrackingPlay.LevelOf");
            ctx.Assert.Equal("game_over", string.Join(",", TrackingPlay.Expected(TrkSelf.Case(plan, "S1-self").steps[1])), "a step waits for its events, not the must-not-come ones", "TrackingPlay.Expected");
            ctx.Step("the planted rule is on a copy");
            var (planted, param) = TrackingPlay.PlantRule(plan, "game_start");
            ctx.Assert.Equal("ID", param, "the planted parameter (game_start's first required one)", "TrackingPlay.PlantRule");
            ctx.Assert.Equal("=qa_planted_wrong_value", planted.events.First(e => e.name == "game_start").@params.First(p => p.name == "ID").rule, "the planted rule", "TrackingPlay.PlantRule");
            ctx.Assert.Equal("uuid", plan.events.First(e => e.name == "game_start").@params.First(p => p.name == "ID").rule, "the real expected results are untouched", "TrackingPlay.PlantRule copies");
            ctx.Step("expected events never sent, once per step and event");
            var never = TrackingCaseRecord.NotSent(new[] { new ValNotSeen { what = "step 2 (level.win): game_over.ID =event(game_start@1).ID" }, new ValNotSeen { what = "step 2 (level.win): game_over.context =1" }, new ValNotSeen { what = "step 3 (level.resume): no game_start (step not reached)" } });
            ctx.Assert.Equal("2 level.win game_over", string.Join(" | ", never.Select(n => $"{n.step} {n.action} {n.ev}")), "never sent", "TrackingCaseRecord.NotSent");
            yield break;
        }
    }

    [QATest("SELF-TRK-002", "Tracking: judged by the Live Check's engine; a planted rule and a never-sent event FAIL (controls); results decided", NeedsEnvironment = false)]
    public sealed class TrkJudge : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var plan = TrkSelf.Plan();
            var id = Guid.NewGuid().ToString();

            ctx.Step("free play: a valid start and win pass; the event the test is about must come");
            var free = new TrackingPlay.Session(plan, null, null);
            free.Judge(ValPlan.Start(id), 1, "screen.gameplay"); free.Judge(ValPlan.Win(id, 5), 6, "popup.win"); free.Finish(7);
            ctx.Assert.Equal("", TrkSelf.Words(TrackingPlay.Problems(free, "game_start")), "problems of a good start and win", "D-070 (4)");
            ctx.Assert.Equal("tutorial: tutorial sent / never sent", TrkSelf.Words(TrackingPlay.Problems(free, "tutorial")), "an event the test needs never came", "D-070 (4)");
            ctx.Assert.True(Catch(() => TrackingPlay.Decide(ctx, free, "game_start")) == null, "a good window passes", "TrackingPlay.Decide");

            ctx.Step("control: the planted game_start rule fails, naming what was sent");
            var (planted, _) = TrackingPlay.PlantRule(plan, "game_start");
            var bad = new TrackingPlay.Session(planted, null, null, planted: true);
            var row = bad.Judge(ValPlan.Start(id), 1, "screen.gameplay"); bad.Finish(2);
            ctx.Assert.True(row.planted && row.verdict == "FAIL", "the planted row: " + row.verdict, "control TRK-START-901 (RULES R8.2)");
            var failed = Catch(() => TrackingPlay.Decide(ctx, bad));
            ctx.Assert.True(failed is QAAssertionException a && a.What == "game_start: ID" && a.Actual.Contains(id.Substring(0, 8)), "the planted rule fails the test: " + failed?.Message, "RULES R7.8");

            ctx.Step("a test case: both steps done pass; a win that sent nothing fails \"never sent\"");
            var sc = TrkSelf.Case(plan, "S1-self");
            var good = new TrackingPlay.Session(plan, sc, null);
            good.Judge(ValPlan.Start(id), 1, "screen.gameplay");
            ctx.Assert.True(good.StepDone("1") && !good.StepDone("2"), "step 1 done when game_start came", "scenario rules");
            good.Judge(ValPlan.Win(id, 5), 6, "popup.win"); good.Finish(7);
            ctx.Assert.True(good.StepDone("2"), "step 2 done when game_over came", "scenario rules");
            ctx.Assert.Equal("", TrkSelf.Words(TrackingPlay.Problems(good)), "problems of a good test case", "D-070");
            var missing = new TrackingPlay.Session(plan, sc, null);
            missing.Judge(ValPlan.Start(id), 1, "screen.gameplay"); missing.Finish(20);
            ctx.Assert.Equal("step 2 (win the level): game_over: game_over sent / never sent", TrkSelf.Words(TrackingPlay.Problems(missing)), "a played step whose event never came", "D-070 (4)");
            var wrong = new TrackingPlay.Session(plan, sc, null);
            wrong.Judge(ValPlan.Start(id), 1, "screen.gameplay"); wrong.Judge(ValPlan.Win(Guid.NewGuid().ToString(), 5), 6, "popup.win"); wrong.Finish(7);
            ctx.Assert.True(TrackingPlay.Problems(wrong).Any(p => p.what == "game_over: ID"), "game_over with another game's ID fails its step: " + TrkSelf.Words(TrackingPlay.Problems(wrong)), "=event(game_start@1).ID");

            ctx.Step("an event the game sends but the test doesn't know is Extra, not a failure");
            var extra = new TrackingPlay.Session(plan, null, null);
            var x = extra.Judge(ValPlan.Ev("level_up", ("n", 1L)), 1, "screen.home"); extra.Finish(2);
            ctx.Assert.True(x.verdict == "UNEXPECTED" && TrackingPlay.Problems(extra).Count == 0, "extra event: " + x.verdict, "D-070 (4)");
            yield break;
        }

        static Exception Catch(Action a) { try { a(); return null; } catch (Exception e) { return e; } }
    }
}

namespace QA.Automation.SelfSuite
{
    // WP-TRUST self-tests (D-072, SIGNATURE_INDEX section 15): the new steps, the "not checked in this run" list and the
    // plain "expected" words, on inline data only.
    [QATest("SELF-TRK-003", "Tracking: booster, lose and restart steps are runnable; which booster a step names; what was not checked; expected values in words", NeedsEnvironment = false)]
    public sealed class TrkTrust : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("a lose-restart-win case and a booster case run; watching an ad still doesn't");
            ScenarioSpec Case(params string[] actions) => new ScenarioSpec { id = "x", steps = actions.Select((a, i) => new ScenarioStep { step = (i + 1).ToString(), action = a }).ToList() };
            ctx.Assert.Equal(null, TrackingPlay.NotRunnable(Case("level.load N", "level.lose", "level.restart", "level.win")), "S3-shaped case runnable", "D-072 (4)");
            ctx.Assert.Equal(null, TrackingPlay.NotRunnable(Case("level.load 5", "booster.use booster.hint", "level.win")), "a booster case runnable", "D-072 (4)");
            var why = TrackingPlay.NotRunnable(Case("level.load N", "ad.watch"));
            ctx.Assert.True(why != null && why.EndsWith("the phone can't do that by itself yet"), "watching an ad is not automatic (ads off, D-069): " + why, "D-054a");

            ctx.Step("which booster a step names");
            var boosters = new List<string> { "booster.hint", "booster.magnifier" };
            ctx.Assert.Equal("booster.hint", TrackingPlay.BoosterOf("booster.use", boosters), "no name: the first booster", "TrackingPlay.BoosterOf");
            ctx.Assert.Equal("booster.magnifier", TrackingPlay.BoosterOf("booster.use booster.magnifier", boosters), "by its id", "TrackingPlay.BoosterOf");
            ctx.Assert.Equal("booster.magnifier", TrackingPlay.BoosterOf("booster.use Magnifier", boosters), "by its short name, any case", "TrackingPlay.BoosterOf");
            ctx.Assert.Equal(null, TrackingPlay.BoosterOf("booster.use rocket", boosters), "a booster the game hasn't", "TrackingPlay.BoosterOf");
            ctx.Assert.Equal(null, TrackingPlay.BoosterOf("booster.use", new List<string>()), "a game without boosters", "TrackingPlay.BoosterOf");

            ctx.Step("the level where every booster is unlocked, from the expected results");
            var unlocks = new UnlockFlowSpec { unlocks = new List<UnlockSpec> { new UnlockSpec { feature = "booster.hint", unlockLevel = 3 }, new UnlockSpec { feature = "booster.magnifier", unlockLevel = 5 }, new UnlockSpec { feature = "guide.rules", unlockLevel = 9 } } };
            ctx.Assert.Equal(5, TrackingPlay.BoosterLevel(unlocks, boosters), "both boosters usable", "unlock_flow");
            ctx.Assert.Equal(TrackingPlay.PlayLevel, TrackingPlay.BoosterLevel(null, boosters), "no Feature unlocks: level 1", "TrackingPlay.BoosterLevel");

            ctx.Step("not checked in this run: the tested events no test made the game send");
            var plan = ValPlan.Plan;
            var judged = new TrackingPlay.Session(plan, null, null);
            judged.Judge(ValPlan.Start(Guid.NewGuid().ToString()), 1, "screen.gameplay");
            var nc = TrackingPlay.NotChecked(plan, judged.Rows);
            ctx.Assert.True(!nc.Any(n => n.ev == "game_start") && nc.Any(n => n.ev == "game_over"), "not checked: " + string.Join(", ", nc.Select(n => n.ev)), "D-072 (2)");
            plan.events.First(e => e.name == "game_over").notTested = true;
            ctx.Assert.True(!TrackingPlay.NotChecked(plan, judged.Rows).Any(n => n.ev == "game_over"), "an event not picked to test is not listed", "D-064");

            ctx.Step("what a rule expects, in words");
            ctx.Assert.Equal("classic", RuleKinds.Expect("=classic"), "=classic", "RuleKinds.Expect");
            ctx.Assert.Equal("0 or 1", RuleKinds.Expect("in:0|1"), "in:0|1", "RuleKinds.Expect");
            ctx.Assert.Equal("1 or more", RuleKinds.Expect("range:1.."), "range:1..", "RuleKinds.Expect");
            ctx.Assert.Equal("a unique ID", RuleKinds.Expect("uuid"), "uuid", "RuleKinds.Expect");
            ctx.Assert.Equal("not sent", RuleKinds.Expect("absent"), "absent", "RuleKinds.Expect");
            ctx.Assert.Equal("the same ID as game_start in step 1", RuleKinds.Expect("=event(game_start@1).ID"), "=event(game_start@1).ID", "RuleKinds.Expect");

            ctx.Step("the proof of a send: every parameter, sent and expected, a missing one listed too");
            var row = new TrackingPlay.Session(ValPlan.Plan, null, null).Judge(ValPlan.Ev("game_start", ("ID", "not-a-uuid"), ("level_id", "3")), 1, "screen.gameplay");
            var lines = string.Join(" | ", QAValidatePanel.SendLines(row).Select(l => System.Text.RegularExpressions.Regex.Replace(l, "<[^>]+>", "")));
            ctx.Assert.True(lines.Contains("✗ ID: sent not-a-uuid · expected a unique ID") && lines.Contains("level_id: sent 3 · expected"), "the lines: " + lines, "D-072 (1)");
            yield break;
        }
    }
}
