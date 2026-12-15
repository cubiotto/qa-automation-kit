#if QA_AUTOMATION
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PropertyAttribute = NUnit.Framework.PropertyAttribute;

namespace QA.Automation.UnitTests.DataDriven
{
    /// Tracking template (WP-U2, SIGNATURE_INDEX section 10): every tracking_plan row is one case. The game's own
    /// builders run (OneSDKBridge.Tracking, Athena AnalyticsManager) and send through the real AnalyticsManager to the
    /// device's recorder agent; the captured events are judged by the Live Validator's own code: EventValidator for
    /// event and param rows (conditions included), ValidationEngine for scenario rows (RULES R15.4: one evaluator).
    public sealed class TrackingTemplate
    {
        const string Spec = "tracking_plan";
        static IUnitBindings B => ActiveUnitBindings.Current;
        static TrackingPlanSpec Plan() => UnitSpecs.Load<TrackingPlanSpec>(Spec);

        // ------------------------------------------------------------------ cases
        public static IEnumerable<TestCaseData> EventRows()
        {
            foreach (var e in Plan().events.Where(e => !e.notTested))   // WP-PICK: unticked = not tested
                yield return B.TrackingTriggers(e.name).Count == 0
                    ? UnitCases.NotRunnable("UNIT-TRK-001", Spec, e.row, e.name, "T-003", "no call site of this event is bound", e.name)
                    : UnitCases.Case("UNIT-TRK-001", Spec, e.row, e.name, B.KnownIssue("tracking_plan:event:" + e.name), e.name);
        }

        public static IEnumerable<TestCaseData> ParamRows()
        {
            foreach (var e in Plan().events.Where(e => !e.notTested))   // WP-PICK: unticked = not tested
                foreach (var p in e.@params)
                    yield return B.TrackingTriggers(e.name).Count == 0
                        ? UnitCases.NotRunnable("UNIT-TRK-002", Spec, p.row, $"{e.name}.{p.name}", "T-003", "no call site of this event is bound", e.name, p.name)
                        : UnitCases.Case("UNIT-TRK-002", Spec, p.row, $"{e.name}.{p.name}", B.KnownIssue($"tracking_plan:param:{e.name}.{p.name}"), e.name, p.name);
        }

        public static IEnumerable<TestCaseData> ScenarioRows()
        {
            foreach (var s in Plan().scenarios)
            {
                var unbound = Unbound(s);
                foreach (var st in s.steps)
                    foreach (var x in st.expects)
                    {
                        var what = $"{s.id} step {st.step} {x.@event}{(string.IsNullOrEmpty(x.param) ? "" : "." + x.param)} {x.rule}";
                        yield return unbound != null
                            ? UnitCases.NotRunnable("UNIT-TRK-003", Spec, x.row, what, "T-003", unbound, s.id, x.row)
                            : UnitCases.Case("UNIT-TRK-003", Spec, x.row, what, B.KnownIssue($"tracking_plan:scenario:{s.id}/{st.step}/{x.@event}.{x.param}"), s.id, x.row);
                    }
            }
        }

        static string Unbound(ScenarioSpec s)
        {
            if (B.Fixture(s.fixture) == null) return $"fixture '{s.fixture}' isn't bound";
            var missing = s.steps.Where(st => B.ScenarioAction(st.action) == null).Select(st => $"step {st.step} '{st.action}'").ToList();
            return missing.Count > 0 ? "no binding for " + string.Join(", ", missing) : null;
        }

        /// Negative controls (RULES R8.2): a planted rule nothing real can meet, on the first required param, and on the
        /// first scenario value expectation. Both must fail.
        public static IEnumerable<TestCaseData> Controls()
        {
            var plan = Plan();
            var e = plan.events.FirstOrDefault(ev => B.TrackingTriggers(ev.name).Count > 0 && ev.@params.Any(p => p.required));
            if (e != null) yield return UnitCases.Control("UNIT-TRK-901", $"tracking_plan {e.name}.{e.@params.First(p => p.required).name} ={Planted}", "param");
            var s = plan.scenarios.FirstOrDefault(sc => Unbound(sc) == null && sc.steps.Any(st => st.expects.Any(IsValueExpect)));
            if (s != null)
            {
                var st = s.steps.First(x => x.expects.Any(IsValueExpect)); var x0 = st.expects.First(IsValueExpect);
                yield return UnitCases.Control("UNIT-TRK-902", $"tracking_plan {s.id} step {st.step} {x0.@event}.{x0.param} ={Planted}", "scenario");
            }
        }

        const string Planted = "qa.planted";
        /// Simulated play time between two scenario steps (the game's own start time moves back by it).
        const double StepSeconds = 12;
        static bool IsValueExpect(ScenarioExpect x) => !string.IsNullOrEmpty(x.param) && x.rule != "absent";

        // ------------------------------------------------------------------ tests
        [TestCaseSource(nameof(EventRows))]
        public void EventRow(string eventName) => JudgeEvent(Plan(), eventName);

        [TestCaseSource(nameof(ParamRows))]
        public void ParamRow(string eventName, string param) => JudgeParam(Plan(), eventName, param);

        [TestCaseSource(nameof(ScenarioRows))]
        public void ScenarioRow(string scenarioId, string row) => JudgeScenarioRow(Plan(), scenarioId, row);

        [TestCaseSource(nameof(Controls))]
        public void Control(string kind)
        {
            var plan = Plan();
            if (kind == "param")
            {
                var e = plan.events.First(ev => B.TrackingTriggers(ev.name).Count > 0 && ev.@params.Any(p => p.required));
                var p = e.@params.First(x => x.required);
                p.rule = "=" + Planted; p.conditions.Clear();
                JudgeParam(plan, e.name, p.name);
            }
            else
            {
                var s = plan.scenarios.First(sc => Unbound(sc) == null && sc.steps.Any(st => st.expects.Any(IsValueExpect)));
                var x = s.steps.First(st => st.expects.Any(IsValueExpect)).expects.First(IsValueExpect);
                x.rule = "=" + Planted;
                JudgeScenarioRow(plan, s.id, x.row);
            }
        }

        // ------------------------------------------------------------------ judging
        static string Rev => "r" + UnitSpecs.Revision(Spec);

        /// Runs one trigger on a fresh stand-in game and returns the judged events of that name it sent.
        internal static List<CapturedEvent> Fire(TrackingTrigger t, out IUnitGame game, List<string> failures)
        {
            var fx = B.Fixture("");
            game = B.NewGame();
            game.Start(fx.Level, fx.FirstPlay, fx.TutorialsDone);
            try { t.Run(game); }
            catch (Exception ex) { failures.Add($"{t}: the game's function threw {ex.GetType().Name}: {ex.Message}"); return new List<CapturedEvent>(); }
            var sent = game.Captured.Where(e => EventValidator.IsJudged(e) && e.Name == t.Event).ToList();
            if (sent.Count == 0) failures.Add($"{t}: no '{t.Event}' event reached the recorder");
            return sent;
        }

        static void JudgeEvent(TrackingPlanSpec plan, string eventName)
        {
            var failures = new List<string>(); var notes = new List<string>();
            var row = plan.Event(eventName)?.row;
            foreach (var t in B.TrackingTriggers(eventName))
            {
                var sent = Fire(t, out var game, failures);
                using (game)
                    foreach (var e in sent)
                    {
                        var v = EventValidator.Validate(e, plan, new UnitRuleContext(game));
                        foreach (var l in v.Limits.Where(c => c.Verdict == RuleVerdict.Fail))
                            failures.Add($"{t}: Firebase limit {l.Param} expected {l.Expected} (source: KB section 11.2) but was {l.Actual}");
                        notes.Add($"{t.Id}: sent {e.Name} {e.ParamsText()}{(v.Unexpected.Count > 0 ? " | not in the plan: " + string.Join(", ", v.Unexpected) : "")}");
                    }
            }
            Finish($"{Spec} {Rev} {row} {eventName}", failures, notes);
        }

        static void JudgeParam(TrackingPlanSpec plan, string eventName, string param)
        {
            var failures = new List<string>(); var notes = new List<string>();
            var p = plan.Event(eventName).@params.First(x => x.name == param);
            foreach (var t in B.TrackingTriggers(eventName))
            {
                var sent = Fire(t, out var game, failures);
                using (game)
                    foreach (var e in sent)
                    {
                        var checks = EventValidator.Validate(e, plan, new UnitRuleContext(game)).Checks.Where(c => c.Param == param).ToList();
                        foreach (var c in checks)
                        {
                            var line = $"{t}: {param} expected {c.Expected} (source: {c.Source}) but was {c.Actual}{(c.Detail != null ? " [" + c.Detail + "]" : "")}";
                            if (c.Verdict == RuleVerdict.Fail) failures.Add(line);
                            else notes.Add($"{t.Id}: {param} {c.Verdict.ToString().ToUpperInvariant()} rule {c.Rule}: {c.Actual}");
                        }
                    }
            }
            Finish($"{Spec} {Rev} {p.row} {eventName}.{param}", failures, notes);
        }

        static void JudgeScenarioRow(TrackingPlanSpec plan, string scenarioId, string row)
        {
            var failures = new List<string>(); var notes = new List<string>();
            var s = plan.scenarios.First(x => x.id == scenarioId);
            var fx = B.Fixture(s.fixture);
            using (var game = B.NewGame())
            {
                game.Start(fx.Level, fx.FirstPlay, fx.TutorialsDone);
                notes.Add($"fixture {s.fixture}: {fx.How}");
                var engine = new ValidationEngine(plan, s, new UnitRuleContext(game));
                for (int i = 0; i < s.steps.Count; i++)
                {
                    var st = s.steps[i];
                    if (i > 0) game.PlaySeconds(StepSeconds);
                    var a = B.ScenarioAction(st.action);
                    var parts = (st.action ?? "").Trim().Split(new[] { ' ' }, 2);
                    if (a.Signal != null) engine.Signal(a.Signal.Value, game.Now, a.SignalScreen);
                    var mark = game.Captured.Count;
                    try { a.Run(game, parts.Length > 1 ? parts[1] : null); }
                    catch (Exception ex) { failures.Add($"step {st.step} {st.action} ({a.CallSite}): the game's function threw {ex.GetType().Name}: {ex.Message}"); break; }
                    foreach (var e in game.Captured.Skip(mark).Where(EventValidator.IsJudged))
                    {
                        var r = engine.Judge(e, game.Now, "screen.gameplay", false);
                        notes.Add($"step {st.step} {st.action} ({a.CallSite}) at {game.Now:0}s: {e.Name} {e.ParamsText()} -> {r.verdict}{(r.step != null ? " in step " + r.step : "")}");
                    }
                }
                engine.Finish(game.Now);

                var checks = engine.Rows.SelectMany(r => r.checks).Concat(engine.Steps.SelectMany(x => x.checks)).Where(c => c.origin == "scenario" && c.row == row).ToList();
                foreach (var c in checks)
                {
                    var line = $"{c.param} expected {c.expected} (source: {c.source}) but was {c.actual}{(c.detail != null ? " [" + c.detail + "]" : "")}";
                    if (c.verdict == "FAIL") failures.Add(line); else notes.Add($"{c.param} {c.verdict} rule {c.rule}: {c.actual}");
                }
                foreach (var n in engine.NotSeen.Where(n => n.source == row)) failures.Add($"NOT SEEN: {n.what} (source: {Spec} {Rev} {row})");
                if (checks.Count == 0 && !engine.NotSeen.Any(n => n.source == row)) failures.Add($"the expectation {row} was never judged in {scenarioId}");
            }
            Finish($"{Spec} {Rev} {row} {scenarioId}", failures, notes);
        }

        static void Finish(string what, List<string> failures, List<string> notes)
        {
            var known = TestContext.CurrentContext.Test.Properties.Get(UnitCases.KnownIssueProperty) as string;
            if (known != null && failures.Count > 0) failures.Insert(0, $"KNOWN {known} (RULES R2.2):");
            UnitCases.Judge(what, failures, notes);
        }
    }

    /// Rules outside a scenario: =state.* reads the stand-in game, =event(x).p the latest earlier captured event.
    public sealed class UnitRuleContext : IRuleContext
    {
        readonly IUnitGame _game;
        public UnitRuleContext(IUnitGame game) { _game = game; }
        public string State(string field) => _game.State(field);
        public CapturedEvent EventRef(string name, string step, int beforeSeq) =>
            _game.Captured.Where(e => e.Seq < beforeSeq && e.Name == name && EventValidator.IsJudged(e)).LastOrDefault();
        public double? Elapsed(string stepA, string stepB) => null;
    }
}
#endif
