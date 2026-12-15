using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace QA.Automation.Suites.Tracking
{
    // WP-AUTO step 3c (D-070, SIGNATURE_INDEX section 14.2): the TRK tests. The event names are the studio tracking plan's
    // (game_start, game_over); every value they are judged against comes from the expected results.

    static class Trk
    {
        public const string StartState = "level_N_first_play";

        public static ILevelPlay Play() => QAGame.Play ?? throw new QASkipException("this game's adapter gives no level play (ILevelPlay)");

        public static TrackingPlanSpec Plan(string mustSend)
        {
            var plan = QASpecs.Tracking ?? throw new InvalidOperationException("no Tracking events in the expected results (tracking_plan)");
            var ev = plan.events.FirstOrDefault(e => e.name == mustSend);
            if (ev == null) throw new QASkipException($"the expected results have no {mustSend} event");
            if (ev.notTested) throw new QASkipException($"{mustSend} is not picked to be tested (Events in the game code)");
            return plan;
        }

        /// One level in free play (no test case): set up, then judge only the moment that matters (the start, or the win).
        public static IEnumerator FreePlay(QAContext ctx, TrackingPlanSpec plan, string mustSend, bool judgeStart, bool planted = false)
        {
            var play = Play();
            var s = new TrackingPlay.Session(plan, null, QASpecs.Catalog, planted);
            yield return TrackingPlay.SetUp(ctx, play, StartState, TrackingPlay.PlayLevel);
            try
            {
                if (judgeStart)
                {
                    s.Begin(ctx.Now);                                                    // what the game sends when a level starts
                    yield return TrackingPlay.Load(ctx, play, s, new[] { mustSend }, "the start is judged");
                }
                else
                {
                    yield return TrackingPlay.Load(ctx, play, s, new string[0], "not judged: only the win is");
                    s.Begin(ctx.Now);                                                    // what the game sends when the level is won
                    yield return TrackingPlay.Win(ctx, play, s, new[] { mustSend });
                }
                yield return TrackingPlay.Close(ctx, s);
            }
            finally { TrackingPlay.Record(ctx, s); }                              // the rows judged so far, also on a timeout
            TrackingPlay.Decide(ctx, s, mustSend);
        }
    }

    [QATest("TRK-START-001", "Starting a level sends game_start, as expected", TimeoutSec = 120f, FailurePicture = false)]
    public sealed class TrackingStart : QATestCase
    {
        public override IEnumerator Setup(QAContext ctx) { yield break; }   // the start state is the test case's own
        public override IEnumerator Run(QAContext ctx) { yield return Trk.FreePlay(ctx, Trk.Plan("game_start"), "game_start", judgeStart: true); }
    }

    [QATest("TRK-OVER-001", "Winning a level sends game_over, as expected", TimeoutSec = 150f, FailurePicture = false)]
    public sealed class TrackingOverWin : QATestCase
    {
        public override IEnumerator Setup(QAContext ctx) { yield break; }
        public override IEnumerator Run(QAContext ctx) { yield return Trk.FreePlay(ctx, Trk.Plan("game_over"), "game_over", judgeStart: false); }
    }

    /// WP-TRUST T4 (D-072): every booster the game has, used once in one level; each use must send bi_resource_event,
    /// judged by its rules (e.g. balance = the count left). The level is the one where every booster is unlocked.
    [QATest("TRK-RES-001", "Using a booster sends bi_resource_event, as expected", TimeoutSec = 150f, FailurePicture = false)]
    public sealed class TrackingBoosterUse : QATestCase
    {
        const string Event = "bi_resource_event";
        public override IEnumerator Setup(QAContext ctx) { yield break; }

        public override IEnumerator Run(QAContext ctx)
        {
            var plan = Trk.Plan(Event);
            var play = Trk.Play();
            var boosters = play.Boosters ?? new List<string>();
            if (boosters.Count == 0) throw new QASkipException("this game has no booster to use");
            var level = TrackingPlay.BoosterLevel(QASpecs.Unlocks, boosters);
            var s = new TrackingPlay.Session(plan, null, QASpecs.Catalog);
            yield return TrackingPlay.SetUp(ctx, play, Trk.StartState, level);
            try
            {
                yield return TrackingPlay.Load(ctx, play, s, new string[0], "not judged: only the boosters are");
                s.Begin(ctx.Now);
                foreach (var b in boosters)
                {
                    var before = TrackingPlay.Sends(s, Event);
                    yield return TrackingPlay.UseBooster(ctx, play, s, b, new string[0]);
                    yield return TrackingPlay.WaitForSend(ctx, s, Event, before);
                }
                yield return TrackingPlay.Close(ctx, s);
            }
            finally { TrackingPlay.Record(ctx, s); }
            TrackingPlay.Decide(ctx, s, Event);
            ctx.Assert.Equal(boosters.Count, TrackingPlay.Sends(s, Event), $"{Event} sends, one per booster used ({string.Join(", ", boosters.Select(QAWords.Feature))})", TrackingPlay.Source);
        }
    }

    /// WP-TRUST T4 (D-072): a level lost the game's own way; what the game sends then is judged (game_over on a loss).
    [QATest("TRK-OVER-002", "Losing a level sends game_over, as expected", TimeoutSec = 150f, FailurePicture = false)]
    public sealed class TrackingOverLose : QATestCase
    {
        public override IEnumerator Setup(QAContext ctx) { yield break; }

        public override IEnumerator Run(QAContext ctx)
        {
            var plan = Trk.Plan("game_over");
            var play = Trk.Play();
            if (play.LoseScreen == null) throw new QASkipException("this game's map has no lose popup (roles.lose)");
            var s = new TrackingPlay.Session(plan, null, QASpecs.Catalog);
            yield return TrackingPlay.SetUp(ctx, play, Trk.StartState, TrackingPlay.PlayLevel);
            try
            {
                yield return TrackingPlay.Load(ctx, play, s, new string[0], "not judged: only the loss is");
                s.Begin(ctx.Now);
                yield return TrackingPlay.Lose(ctx, play, s, new[] { "game_over" });
                yield return TrackingPlay.Close(ctx, s);
            }
            finally { TrackingPlay.Record(ctx, s); }
            TrackingPlay.Decide(ctx, s, "game_over");
        }
    }

    [QATest("TRK-START-901", "Self-check: a wrong game_start value, planted on purpose, is caught", TimeoutSec = 120f, ExpectedResult = "FAIL", FailurePicture = false)]
    public sealed class TrackingStartControl : QATestCase
    {
        public override IEnumerator Setup(QAContext ctx) { yield break; }

        public override IEnumerator Run(QAContext ctx)
        {
            var (plantedPlan, param) = TrackingPlay.PlantRule(Trk.Plan("game_start"), "game_start");
            if (param == null) throw new QASkipException("game_start has no parameter in the expected results to plant a wrong value on");
            ctx.Step($"planted: game_start.{param} expected qa_planted_wrong_value (not the expected results' rule)");
            var play = Trk.Play();
            var s = new TrackingPlay.Session(plantedPlan, null, QASpecs.Catalog, planted: true);
            yield return TrackingPlay.SetUp(ctx, play, Trk.StartState, TrackingPlay.PlayLevel);
            s.Begin(ctx.Now);
            try
            {
                yield return TrackingPlay.Load(ctx, play, s, new[] { "game_start" }, "the planted rule is judged");
                yield return TrackingPlay.Close(ctx, s);
            }
            finally { TrackingPlay.Record(ctx, s); }
            // caught only for the planted reason: no game_start means nothing was judged (SKIPPED, so the control misses)
            if (!s.Has("game_start")) throw new QASkipException("game_start never came, so the planted rule could not be judged");
            TrackingPlay.Decide(ctx, s);
        }
    }

    /// One automatic test per Tracking_scenarios row (D-070): played step by step and judged by its steps, as a Live Check
    /// with that test case picked. A case with a step the phone can't play is SKIPPED with the reason; one that leaves the
    /// app runs with the PC or a person (D-074) and its record says T3 / T2; a proven bug it hits is Known bug (R2.2).
    [QATest("TRK-TC", "Tracking test cases, played step by step", TimeoutSec = 180f, FailurePicture = false)]
    public sealed class TrackingCaseTest : QATestCase, IDataDrivenTest
    {
        public IEnumerable<TestCaseInstance> Expand(QAContext ctx)
        {
            var plan = QASpecs.Tracking;
            if (plan == null || plan.scenarios == null || plan.scenarios.Count == 0) { yield return new TestCaseInstance { Id = "TRK-TC-000", Title = "Tracking test cases: none in the expected results", Data = null }; yield break; }
            foreach (var sc in plan.scenarios) yield return new TestCaseInstance { Id = "TRK-TC-" + sc.id, Title = TrackingPlay.Title(sc), Data = sc.id };
        }

        public override IEnumerator Setup(QAContext ctx) { yield break; }

        public override IEnumerator Run(QAContext ctx)
        {
            var id = ctx.Data as string ?? throw new InvalidOperationException("no Tracking test cases in the expected results (tracking_plan scenarios)");
            var plan = QASpecs.Tracking ?? throw new InvalidOperationException("no Tracking events in the expected results (tracking_plan)");
            var sc = plan.scenarios.FirstOrDefault(x => x.id == id) ?? throw new QASkipException($"the test case {id} is no longer in the expected results");
            var why = TrackingPlay.NotRunnable(sc);
            if (why != null) throw new QASkipException(why);
            // leaving the app is done for real, by the PC (QA Tool) or a person (Assisted mode): D-074
            if (TrackingPlay.LeavesApp(sc) && QAOutside.Who(ctx) == Helper.None) throw new QASkipException(QAOutside.NobodyWhy("Leaving the app"));
            var play = Trk.Play();
            var level = TrackingPlay.LevelOf(sc);
            var start = string.IsNullOrEmpty(sc.fixture) ? Trk.StartState : sc.fixture;

            var s = new TrackingPlay.Session(plan, sc, QASpecs.Catalog);
            yield return TrackingPlay.SetUp(ctx, play, start, level);
            s.Begin(ctx.Now);
            try
            {
                yield return TrackingPlay.Steps(ctx, play, s, sc);
                yield return TrackingPlay.Close(ctx, s);
            }
            finally { TrackingPlay.Record(ctx, s, sc, start); }
            TrackingPlay.Decide(ctx, s);
        }
    }
}
