using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using QA.Automation.Suites.Flow;
using UnityEngine;

namespace QA.Automation.Suites.Tracking
{
    // WP-AUTO step 3c (D-070, SIGNATURE_INDEX section 14.2): the tracking events as a test template. Written once in Core: no
    // game type, only ILevelPlay (the game map's roles and the win hook), the adapter's start states and the expected
    // results (tracking_plan, frozen, D-037). Every event the game sends is judged by the Live Check's own engine.

    public static class TrackingPlay
    {
        public const string Module = "trk";
        public const string Source = "tracking_plan (Tracking events)";
        /// The level an automatic run plays for "level N" (D-070 (2)): level 1, the one every game has.
        public const int PlayLevel = 1;
        /// The step actions a template can play now (D-070 (5)); using a booster, losing and restarting since WP-TRUST T4
        /// (D-072); leaving a level and the app, and coming back, since step 3e (D-074: the app is left for real, by the PC
        /// or a person).
        public static readonly string[] Actions = { "level.load", "level.win", "wait", "booster.use", "level.lose", "level.restart", "home.back", "level.resume", "app.unfocus", "app.focus" };
        /// How long a step waits for its expected events.
        public static float StepWaitSec => QARunSettings.StepEventSec;   // Test settings (D-076), 15 s by default
        /// A step that only says what must not come (S2's app.focus, S4's level.resume) is watched this long, then closed.
        public const float QuietStepSec = 3f;
        /// How long the lose popup settles before Restart is tapped (its buttons animate in).
        public const float RestartSettleSec = 1.5f;

        public static string Head(string action) => (action ?? "").Trim().Split(' ')[0];
        static string Arg(string action) { var a = (action ?? "").Trim(); var h = Head(a); return a.Length > h.Length ? a.Substring(h.Length).Trim() : ""; }

        /// Null when the template can play every step of the test case; otherwise why not, in plain words.
        public static string NotRunnable(ScenarioSpec s)
        {
            if (s == null || s.steps == null || s.steps.Count == 0) return "this test case has no steps";
            if (Head(s.steps[0].action) != "level.load") return $"it starts with \"{ValidationEngine.Plain(s.steps[0].action)}\", not by starting a level";
            var bad = s.steps.FirstOrDefault(st => !Actions.Contains(Head(st.action)));
            if (bad != null) return $"step {bad.step} needs to {ValidationEngine.Plain(bad.action)}: the phone can't do that by itself yet";
            // the app is frozen while it is away, so leaving it and coming back are played together (QAOutside)
            for (int i = 0; i < s.steps.Count; i++)
            {
                var h = Head(s.steps[i].action);
                if (h == "app.unfocus" && (i + 1 >= s.steps.Count || Head(s.steps[i + 1].action) != "app.focus")) return $"step {s.steps[i].step} leaves the app, and the next step doesn't bring it back (app.focus)";
                if (h == "app.focus" && (i == 0 || Head(s.steps[i - 1].action) != "app.unfocus")) return $"step {s.steps[i].step} brings the app back, but the step before doesn't leave it (app.unfocus)";
            }
            return null;
        }

        /// The case leaves the app, so someone outside it must help (D-074).
        public static bool LeavesApp(ScenarioSpec s) => s?.steps?.Any(st => Head(st.action) == "app.unfocus") == true;

        /// The booster a "booster.use" step names (a feature id like "booster.hint", or its name like "Hint booster"), or
        /// the first one the game has when it names none; null when the game has none or none matches.
        public static string BoosterOf(string action, IReadOnlyList<string> boosters)
        {
            if (boosters == null || boosters.Count == 0) return null;
            var arg = Arg(action);
            if (arg.Length == 0) return boosters[0];
            return boosters.FirstOrDefault(b => string.Equals(b, arg, StringComparison.OrdinalIgnoreCase) || string.Equals(QAWords.Feature(b), arg, StringComparison.OrdinalIgnoreCase)
                                             || string.Equals(b.Substring(b.IndexOf('.') + 1), arg, StringComparison.OrdinalIgnoreCase));
        }

        /// The level the test case plays: the number its first step names, else PlayLevel for "N".
        public static int LevelOf(ScenarioSpec s)
        {
            var arg = s?.steps?.Count > 0 ? Arg(s.steps[0].action) : "";
            return int.TryParse(arg, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 1 ? n : PlayLevel;
        }

        /// The events a step waits for: the ones it expects to come (not the "must not come" ones).
        public static List<string> Expected(ScenarioStep st) =>
            (st?.expects ?? new List<ScenarioExpect>()).Where(x => !(string.IsNullOrEmpty(x.param) && (x.rule ?? "").Trim() == "absent")).Select(x => x.@event).Distinct().ToList();

        /// "Win a level in one go" (or the id when the case has no title).
        public static string Title(ScenarioSpec s) => "Test case: " + (string.IsNullOrEmpty(s?.title) ? s?.id : s.title);

        /// A copy of the expected results with one event's first required parameter planted wrong (control TRK-START-901).
        public static (TrackingPlanSpec plan, string param) PlantRule(TrackingPlanSpec plan, string eventName)
        {
            var copy = JsonConvert.DeserializeObject<TrackingPlanSpec>(JsonConvert.SerializeObject(plan));
            var ev = copy.events.FirstOrDefault(e => e.name == eventName && !e.notTested);
            var p = ev?.@params.FirstOrDefault(x => x.required && !string.IsNullOrEmpty(x.rule)) ?? ev?.@params.FirstOrDefault();
            if (p == null) return (copy, null);
            p.source = $"PLANTED: the rule was {p.rule}";
            p.rule = "=qa_planted_wrong_value";
            p.conditions?.Clear();                                        // a matching condition would replace the planted rule
            p.checkByHand = false;
            return (copy, p.name);
        }

        /// The events the expected results test that no test of the run made the game send (WP-TRUST T2), with the event's
        /// own description from the expected results ("booster / life gained or spent"), in the plan's order.
        public static List<(string ev, string description)> NotChecked(TrackingPlanSpec plan, IEnumerable<ValRow> judged)
        {
            var seen = new HashSet<string>((judged ?? new ValRow[0]).Where(r => r.verdict != EventValidator.NotTested).Select(r => r.@event));
            return (plan?.events ?? new List<EventSpec>()).Where(e => !e.notTested && !seen.Contains(e.name)).Select(e => (e.name, e.description)).ToList();
        }

        // ------------------------------------------------------------------ judging

        /// One test's judging window (D-070 (3)): the events sent from Begin to Finish, judged as they arrive by the Live
        /// Check's engine. Pure apart from the probe and the clock, so SELF drives it with Judge().
        public sealed class Session
        {
            public readonly ValidationEngine Engine;
            readonly bool _planted;
            int _mark; float _t0; double _at; bool _open; string _screen;

            public Session(TrackingPlanSpec plan, ScenarioSpec scenario, EventCatalog catalog, bool planted = false)
            {
                Engine = new ValidationEngine(plan, scenario, new LiveRuleContext(), catalog);
                _planted = planted;
            }

            public bool Open => _open;
            public IReadOnlyList<ValRow> Rows => Engine.Rows;
            public double Now => _open ? _at + Time.realtimeSinceStartup - _t0 : _at;

            /// From here on, the game's events are this test's. runClock: the run's time now (ctx.Now), so a send's time is
            /// when in the run it came; the rules only use differences (=elapsed).
            public void Begin(double runClock = 0) { _mark = QAProbes.Events.Mark(); _t0 = Time.realtimeSinceStartup; _at = runClock; _open = true; }

            /// Judges the events captured since the last call (the tool's own planted events and not-judged ones skipped).
            public void Poll(string screen)
            {
                if (!_open) return;
                foreach (var e in QAProbes.Events.Since(_mark))
                {
                    _mark = Math.Max(_mark, e.Seq);
                    Judge(e, _at + Math.Max(0, e.T - _t0), screen);
                }
                // a screen change sets the time of a step that waits for it (level.resume: the gameplay screen), as in a Live Check
                if (screen != null && screen != _screen) { _screen = screen; Engine.Signal(ValSignal.Screen, Now, screen); }
            }

            /// The app's focus left or came back at that realtime (QAAppState): sets the time of app.unfocus / app.focus steps.
            public void Signal(ValSignal kind, float realtime) { if (_open) Engine.Signal(kind, _at + Math.Max(0, realtime - _t0)); }

            /// Closes the current step by hand, as the Live Check's Next does (a step with nothing to wait for).
            public void Next(string why) { if (_open) Engine.NextStep(Now, why); }

            /// One event, at t seconds into the window.
            public ValRow Judge(CapturedEvent e, double t, string screen)
            {
                if (e.Params.ContainsKey(QAValidator.PlantedParam)) return null;               // a self-test's own event
                if (!EventValidator.IsJudged(e, Engine.Catalog)) return null;
                var row = Engine.Judge(e, Math.Max(0, t), screen, false);
                if (row.verdict == EventValidator.NotTested) { QALog.Info(Module, $"#{row.seq} {row.@event} NOT TESTED | {row.note}"); return row; }
                row.planted = _planted;
                var failed = row.checks.Where(c => c.verdict == "FAIL").ToList();
                QALog.Info(Module, $"#{row.seq} {row.@event} {row.verdict}{(_planted ? " (PLANTED)" : "")}{(row.step != null ? " step " + row.step : "")}" +
                    (failed.Count > 0 ? ": " + string.Join("; ", failed.Select(c => c.ToString())) : "") +
                    (row.unexpected.Count > 0 ? " | not in the plan: " + string.Join(", ", row.unexpected) : "") + (row.note != null ? " | " + row.note : ""));
                return row;
            }

            /// Ends the window: the steps not done are closed, what never came is listed.
            public void Finish(double t) { Engine.Finish(t); _open = false; }

            /// An event of that name arrived in the window (and was judged).
            public bool Has(string name) => Engine.Rows.Any(r => r.@event == name && r.verdict != EventValidator.NotTested);

            public bool StepDone(string step) => Engine.Steps.FirstOrDefault(s => s.step == step)?.status == "done";
        }

        /// The problems of a finished window, in the order they matter: failed checks (an event or a step), then expected
        /// events that never came (a step played: D-070 (4)), then mustSend never sent. Extra and not-tested don't count.
        public static List<(string what, string expected, string actual, string source)> Problems(Session s, string mustSend = null) =>
            AllProblems(s, mustSend).Select(p => (p.what, p.expected, p.actual, p.source)).ToList();

        /// Every problem with the proven bug it is (game map knownBugs, RULES R2.2), or null for a new one.
        public static List<(string what, string expected, string actual, string source, string known)> AllProblems(Session s, string mustSend = null)
        {
            var list = new List<(string, string, string, string, string)>();
            foreach (var r in s.Rows.Where(r => r.verdict != EventValidator.NotTested))
                foreach (var k in r.checks.Where(k => k.verdict == "FAIL"))
                    list.Add(($"{r.@event}: {k.param}", k.expected, k.actual, Where(k), k.known));
            foreach (var st in s.Engine.Steps)
                foreach (var k in st.checks.Where(k => k.verdict == "FAIL"))
                    list.Add(($"step {st.step} ({ValidationEngine.Plain(st.action)})", k.expected, k.actual, Where(k), k.known));
            if (s.Engine.Scenario != null)
                foreach (var (step, action, ev) in TrackingCaseRecord.NotSent(s.Engine.NotSeen))
                    list.Add(($"step {step} ({ValidationEngine.Plain(action)}): {ev}", $"{ev} sent", "never sent", $"test case {s.Engine.Scenario.id} step {step}", null));
            if (mustSend != null && !s.Has(mustSend))
                list.Add(($"{mustSend}", $"{mustSend} sent", "never sent", Source, null));
            return list;
        }

        static string Where(ValCheck k) => k.source + (k.row != null && (k.source == null || !k.source.Contains(k.row)) ? " · " + k.row : "");

        /// The test's result from its window: the first new problem fails it (RULES R7.8 form), with how many more; when
        /// every problem is a proven bug the test is KNOWN with that finding (RULES R2.2), never a new failure.
        public static void Decide(QAContext ctx, Session s, string mustSend = null)
        {
            var all = AllProblems(s, mustSend);
            var fresh = all.Where(x => x.known == null).ToList();
            var known = all.Where(x => x.known != null).ToList();
            string More(int n) => n > 0 ? $" (and {n} more problem{(n > 1 ? "s" : "")})" : "";
            if (fresh.Count > 0)
                throw new QAAssertionException(fresh[0].what + More(all.Count - 1) + (known.Count > 0 ? $"; known bug {string.Join(", ", known.Select(k => k.known).Distinct())} too" : ""), fresh[0].expected, fresh[0].actual, fresh[0].source);
            if (known.Count > 0)
                throw new QAAssertionException($"known bug {string.Join(", ", known.Select(k => k.known).Distinct())}: " + known[0].what + More(known.Count - 1), known[0].expected, known[0].actual, known[0].source, known[0].known);
            var judged = s.Rows.Count(r => r.verdict == "PASS" || r.verdict == "UNEXPECTED");
            ctx.Assert.True(true, $"{judged} event(s) judged, every check passed" + (s.Engine.Steps.Count > 0 ? $"; {s.Engine.Steps.Count} step(s) done" : ""), Source);
        }

        // ------------------------------------------------------------------ on the device

        /// The game plays a level, in the start state a test case names (before the window opens). Ads are switched off
        /// first (D-069) and the save is put back when the run ends (RULES R7.2).
        public static IEnumerator SetUp(QAContext ctx, ILevelPlay play, string startState, int level)
        {
            var fixtures = ctx.Game.Fixtures.ForStartState(startState, level) ?? throw new QASkipException($"this game can't set up the start state \"{startState}\"");
            QAStateGuard.CaptureIfNeeded();
            yield return FlowUnlock.AdsOff(ctx, play);
            ctx.Step($"start state: {startState} at level {level}");
            foreach (var id in FixtureList.Split(fixtures))
            {
                ctx.Step("start state", id);
                yield return ctx.Game.Fixtures.Apply(ctx, id);
            }
            yield return ctx.WaitScreen(play.HomeScreen, 15f);
            ctx.Assert.Equal(level, play.Level, "the level Play starts", "start state " + fixtures);
        }

        /// level.load: Play from Home, then the step's events (judged as they come).
        public static IEnumerator Load(QAContext ctx, ILevelPlay play, Session s, IList<string> waitFor, string why)
        {
            ctx.Step($"start the level ({why})");
            yield return Polling(s, ctx.Do(play.PlayAction));
            yield return PollUntil(ctx, s, waitFor, StepWaitSec);
        }

        /// level.win: the game's own way to win, then the step's events, then the win popup is left like a player does.
        public static IEnumerator Win(QAContext ctx, ILevelPlay play, Session s, IList<string> waitFor)
        {
            yield return Polling(s, ctx.WaitUntil("the level takes input", () => play.LevelReady, 15f));
            ctx.Step("win the level");
            yield return Polling(s, play.WinLevel(ctx));
            yield return PollUntil(ctx, s, waitFor, StepWaitSec);
            yield return Polling(s, ctx.WaitScreen(play.WinScreen, 15f));
            yield return Polling(s, ctx.Do(play.WinExitAction));
        }

        /// booster.use (WP-TRUST T4): the game's own way to use one booster on the open level, then the step's events.
        public static IEnumerator UseBooster(QAContext ctx, ILevelPlay play, Session s, string booster, IList<string> waitFor)
        {
            yield return Polling(s, ctx.WaitUntil("the level takes input", () => play.LevelReady, 15f));
            ctx.Step($"use the {QAWords.Feature(booster)}");
            yield return Polling(s, play.UseBooster(ctx, booster));
            yield return PollUntil(ctx, s, waitFor, StepWaitSec);
        }

        /// level.lose: the game's own way to lose the open level, then the step's events (the lose popup stays open).
        public static IEnumerator Lose(QAContext ctx, ILevelPlay play, Session s, IList<string> waitFor)
        {
            if (play.LoseScreen == null) throw new QASkipException("this game's map has no lose popup (roles.lose)");
            yield return Polling(s, ctx.WaitUntil("the level takes input", () => play.LevelReady, 15f));
            ctx.Step("lose the level");
            yield return Polling(s, play.LoseLevel(ctx));
            yield return PollUntil(ctx, s, waitFor, StepWaitSec);
        }

        /// level.restart: the lose popup's Restart button, then the level takes input again and the step's events come.
        public static IEnumerator Restart(QAContext ctx, ILevelPlay play, Session s, IList<string> waitFor)
        {
            if (play.RestartAction == null) throw new QASkipException("this game's map has no restart button on the lose popup (roles.loseRestart)");
            yield return Polling(s, ctx.WaitScreen(play.LoseScreen, 15f));
            // a lose popup's buttons often grow in after it opens (DinoDoku: 0.5 s, then 0.35 s): tap once a player sees them
            yield return Polling(s, ctx.Idle(RestartSettleSec));
            ctx.Step("restart the level");
            yield return Polling(s, ctx.Do(play.RestartAction));
            yield return Polling(s, ctx.WaitUntil("the level takes input again", () => play.LevelReady, 15f));
            yield return PollUntil(ctx, s, waitFor, StepWaitSec);
        }

        /// home.back (step 3e): the gameplay screen's back button, as a player leaves a level; then Home and the step's events.
        public static IEnumerator BackHome(QAContext ctx, ILevelPlay play, Session s, IList<string> waitFor)
        {
            if (play.LeaveAction == null) throw new QASkipException("this game's map has no way back from the gameplay screen (its back button)");
            yield return Polling(s, ctx.WaitUntil("the level takes input", () => play.LevelReady, 15f));
            ctx.Step("go back to Home from the level");
            yield return Polling(s, ctx.Do(play.LeaveAction));
            yield return Polling(s, ctx.WaitScreen(play.HomeScreen, 15f));
            yield return PollUntil(ctx, s, waitFor, StepWaitSec);
        }

        /// level.resume (step 3e): Play again from Home; the saved level opens and takes input.
        public static IEnumerator Resume(QAContext ctx, ILevelPlay play, Session s, IList<string> waitFor)
        {
            ctx.Step("play again: the saved level should come back");
            yield return Polling(s, ctx.Do(play.PlayAction));
            yield return Polling(s, ctx.WaitUntil("the level takes input again", () => play.LevelReady, 15f));
            yield return PollUntil(ctx, s, waitFor, StepWaitSec);
        }

        /// app.unfocus (step 3e, D-074): the app is left for real and comes back (the PC or a person); the app is frozen
        /// while away, so the events it sent as it left are judged once it is back, with the step's time set to the pause.
        public static IEnumerator LeaveApp(QAContext ctx, Session s, IList<string> waitFor, Action<LeaveResult> done)
        {
            LeaveResult left = null;
            yield return QAOutside.LeaveAndComeBack(ctx, r => left = r);
            s.Signal(ValSignal.Unfocus, left.pausedAt);
            s.Poll(QAScreens.Current());
            yield return PollUntil(ctx, s, waitFor, StepWaitSec);
            done(left);
        }

        /// Judges until one more send of that event came than before (or the time is up).
        public static IEnumerator WaitForSend(QAContext ctx, Session s, string ev, int before) =>
            PollUntil(ctx, s, null, StepWaitSec, () => Sends(s, ev) > before);

        public static int Sends(Session s, string ev) => s.Rows.Count(r => r.@event == ev && r.verdict != EventValidator.NotTested);

        /// The level where every booster can be used: the highest unlock level the expected results give them (frozen,
        /// unlock_flow), else PlayLevel.
        public static int BoosterLevel(UnlockFlowSpec unlocks, IReadOnlyList<string> boosters)
        {
            var levels = (unlocks?.unlocks ?? new List<UnlockSpec>()).Where(u => boosters != null && boosters.Contains(u.feature)).Select(u => u.unlockLevel).ToList();
            return levels.Count == 0 ? PlayLevel : Math.Max(PlayLevel, levels.Max());
        }

        /// Plays one test case step by step (the window is open), each step waiting for its expected events.
        public static IEnumerator Steps(QAContext ctx, ILevelPlay play, Session s, ScenarioSpec sc)
        {
            LeaveResult left = null;
            foreach (var st in sc.steps)
            {
                var want = Expected(st);
                ctx.Step($"step {st.step}: {ValidationEngine.Plain(st.action)}{(want.Count > 0 ? " (expects " + string.Join(", ", want) + ")" : "")}");
                switch (Head(st.action))
                {
                    case "level.load": yield return Load(ctx, play, s, want, "step " + st.step); break;
                    case "level.win": yield return Win(ctx, play, s, want); break;
                    case "booster.use":
                    {
                        var b = BoosterOf(st.action, play.Boosters) ?? throw new QASkipException($"step {st.step}: this game has no booster \"{Arg(st.action)}\" (it has: {string.Join(", ", (play.Boosters ?? new List<string>()).Select(QAWords.Feature))})");
                        yield return UseBooster(ctx, play, s, b, want);
                        break;
                    }
                    case "level.lose": yield return Lose(ctx, play, s, want); break;
                    case "level.restart": yield return Restart(ctx, play, s, want); break;
                    case "home.back": yield return BackHome(ctx, play, s, want); break;
                    case "level.resume": yield return Resume(ctx, play, s, want); break;
                    case "app.unfocus": yield return LeaveApp(ctx, s, want, r => left = r); break;
                    case "app.focus":
                        // already back (the app.unfocus step left and came back in one go): the step's time is when it came back
                        if (left == null) throw new QASkipException(NotRunnable(sc));
                        ctx.Step($"back in the game after {QALog.Num(left.awaySec, "0.0")} s away ({left.helper})");
                        s.Signal(ValSignal.Focus, left.resumedAt);
                        yield return PollUntil(ctx, s, want, StepWaitSec);
                        break;
                    case "wait":
                        float.TryParse(Arg(st.action), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sec);
                        yield return Polling(s, ctx.Idle(Mathf.Clamp(sec, 0f, 120f)));
                        break;
                    default: throw new QASkipException(NotRunnable(sc));
                }
                if (want.Count == 0)
                {
                    // nothing to wait for (only what must not come): watched a moment, then closed as the Live Check's Next does
                    yield return PollUntil(ctx, s, null, QuietStepSec);
                    if (!s.StepDone(st.step) && s.Engine.CurrentStep?.step == st.step) s.Next($"watched {QALog.Num(QuietStepSec, "0")} s after the step");
                }
                yield return PollUntil(ctx, s, null, 0f, () => s.StepDone(st.step));
                if (!s.StepDone(st.step)) QALog.Info(Module, $"{ctx.TestId}: step {st.step} not done after {StepWaitSec} s ({s.Engine.NextHint()})");
            }
        }

        /// Settles (late events of the last step) and closes the window.
        public static IEnumerator Close(QAContext ctx, Session s, float settleSec = 1.5f)
        {
            yield return PollUntil(ctx, s, null, settleSec);
            s.Finish(s.Now);
            QALog.Info(Module, $"{ctx.TestId}: window closed · {s.Engine.Counts()}");
        }

        /// Runs a step of the play while judging every frame (so =state.* rules read the game as the event arrives).
        static IEnumerator Polling(Session s, IEnumerator body)
        {
            var inner = new QAScheduler(body);
            while (inner.Tick()) { s.Poll(QAScreens.Current()); yield return null; }
            s.Poll(QAScreens.Current());
            if (inner.Error != null) throw new QANestedException(inner.Error);
        }

        /// Judges until every named event came (and, if given, the condition holds), or the time is up. Never throws:
        /// what didn't come is the verdict's business ("never sent").
        static IEnumerator PollUntil(QAContext ctx, Session s, IList<string> events, float seconds, Func<bool> until = null)
        {
            var end = Time.realtimeSinceStartup + (seconds > 0 ? seconds : StepWaitSec);
            bool Done() => (events == null || events.All(s.Has)) && (until == null || until());
            while (true)
            {
                s.Poll(QAScreens.Current());
                if (seconds > 0 && events == null && until == null) { if (Time.realtimeSinceStartup >= end) yield break; }
                else if (Done() || Time.realtimeSinceStartup >= end) yield break;
                yield return null;
            }
        }

        /// The window's rows and steps into the test's record (the report's Tracking events).
        public static void Record(QAContext ctx, Session s, ScenarioSpec sc = null, string startState = null)
        {
            foreach (var r in s.Rows.Where(r => r.verdict != EventValidator.NotTested)) { r.test = ctx.TestId; ctx.Record.tracking.Add(r); }
            if (sc != null)
                ctx.Record.trackingCase = new TrackingCaseRecord { id = sc.id, title = sc.title, startState = startState, steps = s.Engine.Steps.ToList(), notSeen = s.Engine.NotSeen.ToList() };
        }
    }
}
