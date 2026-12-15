using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace QA.Automation
{
    /// The Live Validator's judge (SIGNATURE_INDEX section 3.4, RULES R15.6/R15.7). Pure logic with no Unity call:
    /// each captured event is judged against its event spec and, when a scenario is picked, against that scenario's
    /// step, following the "Scenario rules" of the index exactly. Times are session seconds, passed in by the caller.
    public sealed class ValidationEngine
    {
        TrackingPlanSpec _plan;
        readonly ScenarioSpec _scenario;
        readonly IRuleContext _live;
        readonly ScenarioContext _ctx;
        ValEngineState _s = new ValEngineState();

        /// catalog (WP-PICK): the events the game code sends; those not picked are NOT TESTED (quiet), not Extra.
        public ValidationEngine(TrackingPlanSpec plan, ScenarioSpec scenario, IRuleContext live, EventCatalog catalog = null)
        {
            _plan = plan; _scenario = scenario; _live = live; Catalog = catalog;
            _ctx = new ScenarioContext(this);
            if (scenario != null)
                foreach (var st in scenario.steps) _s.steps.Add(new ValStep { step = st.step, action = st.action, row = st.row });
            if (_s.steps.Count > 0) { _s.steps[0].status = "current"; _s.steps[0].currentT = 0; }
        }

        public ScenarioSpec Scenario => _scenario;
        public IReadOnlyList<ValRow> Rows => _s.rows;
        public IReadOnlyList<ValStep> Steps => _s.steps;
        public IReadOnlyList<ValNotSeen> NotSeen => _s.notSeen;
        /// Step 4b-d: the events the session watches (null = all); free play's never-sent list names watched events only.
        public Func<string, bool> Watched;
        public bool Finished => _s.finished;
        public ValStep CurrentStep => _s.current < _s.steps.Count ? _s.steps[_s.current] : null;
        public IEnumerable<ValUnexpected> Unexpected => _s.unexpected.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new ValUnexpected { what = kv.Key, count = kv.Value });
        /// WP-PICK: the events that arrived but are not tested (Technical details only), with how many times.
        public IEnumerable<ValUnexpected> NotTestedEvents => (_s.notTested ?? new Dictionary<string, int>()).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new ValUnexpected { what = kv.Key, count = kv.Value });
        public EventCatalog Catalog { get; private set; }
        public void UseCatalog(EventCatalog catalog) => Catalog = catalog;

        /// WP-V3: the owner saved new event rules mid-session; the next events are judged by them. The scenario
        /// (its steps) stays as the session started.
        public void UsePlan(TrackingPlanSpec plan) { if (plan != null) _plan = plan; }
        public TrackingPlanSpec Plan => _plan;

        public ValEngineState Save() => _s;
        public void Restore(ValEngineState state) { _s = state ?? new ValEngineState(); }

        // ------------------------------------------------------------------ judging
        public ValRow Judge(CapturedEvent e, double t, string screen, bool planted)
        {
            var judged = e;
            if (planted)
            {
                // the planted marker isn't part of what is being judged
                judged = new CapturedEvent { Seq = e.Seq, T = e.T, Agent = e.Agent, Name = e.Name, Layer = e.Layer, Screen = e.Screen };
                foreach (var kv in e.Params) if (kv.Key != QAValidator.PlantedParam) judged.Params[kv.Key] = kv.Value;
            }
            var v = EventValidator.Validate(judged, _plan, _ctx, Catalog);
            var row = new ValRow { seq = e.Seq, t = Math.Round(t, 2), @event = e.Name, screen = screen, planted = planted, @params = new Dictionary<string, object>(judged.Params) };
            if (v.Verdict == EventValidator.NotTested)
            {
                // WP-PICK (D-063): quiet. Not in the live list, not Extra; counted for Technical details. Test cases still
                // check the events their steps name.
                row.verdict = EventValidator.NotTested; row.note = v.Detail;
                if (!planted && _s.steps.Count > 0 && ScenarioNames(e.Name)) { JudgeInScenario(judged, t, row); if (row.checks.Count > 0) { row.verdict = row.checks.Any(c => c.verdict == "FAIL") ? "FAIL" : "PASS"; _s.rows.Add(row); return row; } }
                if (planted) { _s.rows.Add(row); return row; }
                if (_s.notTested == null) _s.notTested = new Dictionary<string, int>();
                _s.notTested[e.Name] = (_s.notTested.TryGetValue(e.Name, out var k) ? k : 0) + 1;
                return row;
            }
            row.checks.AddRange(v.Checks.Select(c => From(c, "spec")));
            row.checks.AddRange(v.Limits.Select(c => From(c, "limits")));
            row.unexpected.AddRange(v.Unexpected);

            if (!planted && _s.steps.Count > 0) JudgeInScenario(judged, t, row);
            // a FAIL on a proven bug stays FAIL and says which one (RULES R2.2, D-074)
            if (!planted) foreach (var c in row.checks.Where(c => c.verdict == "FAIL")) c.known = QAKnownBugs.ForCheck(_scenario?.id, row.step, e.Name, c);

            row.verdict =row.checks.Any(c => c.verdict == "FAIL") ? "FAIL" : row.unexpected.Count > 0 ? "UNEXPECTED" : "PASS";
            if (!planted)
            {
                if (!_s.seen.Contains(e.Name)) _s.seen.Add(e.Name);
                foreach (var u in row.unexpected)
                {
                    var key = u.StartsWith("(") ? $"event {e.Name} {u}" : $"{e.Name}.{u} (param not in the plan)";
                    _s.unexpected[key] = (_s.unexpected.TryGetValue(key, out var n) ? n : 0) + 1;
                }
            }
            _s.rows.Add(row);
            return row;
        }

        void JudgeInScenario(CapturedEvent e, double t, ValRow row)
        {
            if (_s.current >= _s.steps.Count) { row.note = "after the scenario's last step: judged by the event spec only"; return; }
            var cur = _s.steps[_s.current];

            // an event the current step says must not come (scenario rules, second bullet)
            var absent = Expects(cur).Where(x => x.@event == e.Name && IsAbsentEvent(x)).ToList();
            if (absent.Count > 0)
            {
                foreach (var x in absent)
                    row.checks.Add(new ValCheck { param = $"({e.Name} in step {cur.step})", rule = "absent", expected = $"no {e.Name} during step {cur.step} ({cur.action})", actual = $"{e.Name} #{e.Seq} arrived", source = Source(cur, x), row = x.row, verdict = "FAIL", origin = "scenario" });
                row.step = cur.step;
                return;
            }

            int target = -1;
            for (int j = _s.current; j < _s.steps.Count; j++)
                if (PositiveEvents(_s.steps[j]).Contains(e.Name) && !_s.steps[j].events.ContainsKey(e.Name)) { target = j; break; }
            if (target < 0) { row.note = $"not expected by scenario step {cur.step} or later: judged by the event spec only"; return; }

            var targetStep = _s.steps[target];
            for (int k = _s.current; k < target; k++) Close(_s.steps[k], t, $"skipped: {e.Name} #{e.Seq} of step {targetStep.step} arrived");
            _s.current = target;
            var st = targetStep;
            st.status = "current";
            if (st.currentT == null) st.currentT = t;
            st.events[e.Name] = new ValEventRef { seq = e.Seq, t = Math.Round(t, 2), @params = new Dictionary<string, object>(e.Params) };
            if (st.anchorT == null) { st.anchorT = Math.Round(t, 2); st.anchorHow = $"first event ({e.Name} #{e.Seq})"; }
            row.step = st.step;

            foreach (var x in Expects(st).Where(x => x.@event == e.Name && !IsAbsentEvent(x)))
            {
                ValCheck c;
                if (string.IsNullOrEmpty(x.param))
                    c = new ValCheck { param = $"({e.Name})", rule = x.rule, expected = $"{e.Name} in step {st.step}", actual = $"#{e.Seq}", verdict = "PASS" };
                else
                {
                    var present = e.Params.TryGetValue(x.param, out var value);
                    var r = RuleEvaluator.Evaluate(x.rule, present, value, _ctx, e.Seq);
                    c = new ValCheck { param = x.param, rule = x.rule, expected = r.Expected, actual = r.Actual, verdict = Word(r.Verdict), detail = r.Detail };
                }
                c.source = Source(st, x); c.row = x.row; c.origin = "scenario";
                row.checks.Add(c);
            }

            if (PositiveEvents(st).All(n => st.events.ContainsKey(n)))
            {
                Close(st, t, "all its expected events arrived");
                Advance(t);
            }
        }

        /// A signal from the app (focus, screen change): sets the time of steps whose action it is (scenario rules).
        public void Signal(ValSignal kind, double t, string screen = null)
        {
            var cur = CurrentStep;
            if (cur == null || cur.anchorT != null) return;
            var action = (cur.action ?? "").Trim();
            if (kind == ValSignal.Focus && (action.StartsWith("app.focus") || action.StartsWith("app.foreground"))) Anchor(cur, t, "focus came back");
            else if (kind == ValSignal.Unfocus && (action.StartsWith("app.unfocus") || action.StartsWith("app.background"))) Anchor(cur, t, "focus lost");
            else if (kind == ValSignal.Screen && screen == "screen.gameplay" && action.StartsWith("level.resume")) Anchor(cur, t, "gameplay appeared");
        }

        static void Anchor(ValStep st, double t, string how) { st.anchorT = Math.Round(t, 2); st.anchorHow = how; }

        /// "Next": the person says the current step is done.
        public bool NextStep(double t, string why)
        {
            var cur = CurrentStep;
            if (cur == null) return false;
            Close(cur, t, why);
            Advance(t);
            return true;
        }

        public void Finish(double t)
        {
            if (_s.finished) return;
            for (int k = _s.current; k < _s.steps.Count; k++) Close(_s.steps[k], t, _s.steps[k].status == "pending" ? "not reached: the session ended" : "the session ended");
            _s.current = _s.steps.Count;
            if (_s.steps.Count == 0 && _plan != null)
                foreach (var ev in _plan.events.Where(ev => !ev.notTested && (Watched == null || Watched(ev.name)) && !_s.seen.Any(n => EventNames.Matches(ev.name, n))))
                    _s.notSeen.Add(new ValNotSeen { what = $"event {ev.name} (free play: never sent in this session)", source = ev.row });
            _s.finished = true;
        }

        void Close(ValStep st, double t, string how)
        {
            if (st.status == "done") return;
            foreach (var x in Expects(st))
            {
                if (IsAbsentEvent(x))
                {
                    if (Violated(st, x.@event)) continue;                  // already a FAIL on arrival
                    // no event of that name came while the step was current, or it would have failed on arrival
                    st.checks.Add(new ValCheck { param = $"({x.@event} in step {st.step})", rule = "absent", expected = $"no {x.@event} during step {st.step}", actual = st.status == "pending" ? "(step not reached)" : "none came", verdict = st.status == "pending" ? "SKIP" : "PASS", source = Source(st, x), row = x.row, origin = "scenario" });
                    if (st.status == "pending") _s.notSeen.Add(new ValNotSeen { what = $"step {st.step} ({st.action}): no {x.@event} (step not reached)", source = x.row });
                }
                else if (!st.events.ContainsKey(x.@event))
                    _s.notSeen.Add(new ValNotSeen { what = $"step {st.step} ({st.action}): {x.@event}{(string.IsNullOrEmpty(x.param) ? "" : "." + x.param)} {x.rule}", source = x.row });
            }
            if (st.currentT == null) st.currentT = t;
            st.status = "done";
            st.closedHow = how;
        }

        bool Violated(ValStep st, string name) =>
            _s.rows.Any(r => r.step == st.step && r.@event == name && r.checks.Any(c => c.origin == "scenario" && c.rule == "absent" && c.verdict == "FAIL"));

        void Advance(double t)
        {
            _s.current++;
            if (_s.current < _s.steps.Count) { var n = _s.steps[_s.current]; n.status = "current"; if (n.currentT == null) n.currentT = t; }
        }

        // ------------------------------------------------------------------ counts and hints
        public ValCounts Counts()
        {
            var c = new ValCounts();
            IEnumerable<ValCheck> all = _s.rows.Where(r => !r.planted).SelectMany(r => r.checks).Concat(_s.steps.SelectMany(s => s.checks));
            foreach (var k in all)
                switch (k.verdict) { case "PASS": c.pass++; break; case "FAIL": c.fail++; break; case "WARN": c.warn++; break; default: c.skipped++; break; }
            foreach (var st in _s.steps.Where(s => s.status != "done"))
                c.pending += Expects(st).Count(x => IsAbsentEvent(x) || !st.events.ContainsKey(x.@event));
            c.notSeen = _s.notSeen.Count;
            c.unexpected = _s.unexpected.Values.Sum();
            c.notTested = _s.notTested?.Values.Sum() ?? 0;
            return c;
        }

        public string Result => Counts().fail > 0 ? "FAIL" : "PASS";

        /// What to do next, in plain words (the HUD and the panel show it).
        public string NextHint()
        {
            if (_s.steps.Count == 0) return "Free play: every tracking event is judged as it arrives.";
            var cur = CurrentStep;
            if (cur == null) return $"Scenario {_scenario?.id} done: all {_s.steps.Count} steps. Stop the session for the report.";
            var expects = Expects(cur).ToList();
            var want = PositiveEvents(cur).Where(n => !cur.events.ContainsKey(n)).ToList();
            var none = expects.Where(IsAbsentEvent).Select(x => x.@event).Distinct().ToList();
            var tail = want.Count > 0 ? $"expects {string.Join(", ", want)}" : none.Count > 0 ? $"no {string.Join(", ", none)} may come; tap Next when done" : "tap Next when done";
            return $"Step {cur.step}/{_s.steps.Count}: {Plain(cur.action)} ({tail})";
        }

        /// A scenario action in plain words (SIGNATURE_INDEX section 5.1 vocabulary).
        public static string Plain(string action)
        {
            var a = (action ?? "").Trim();
            var head = a.Split(' ')[0];
            var arg = a.Length > head.Length ? a.Substring(head.Length).Trim() : "";
            switch (head)
            {
                case "level.load": return arg == "N" || arg == "" ? "start a level you haven't started yet" : $"start level {arg}";
                case "level.win": return "win the level";
                case "level.lose": return "lose the level (run out of lives)";
                case "level.restart": return "restart the level";
                case "level.resume": return "play again to resume the saved level";
                case "level.abandon": case "home.back": return "go Back to Home from the level";
                case "app.unfocus": case "app.background": return "send the app to the background";
                case "app.focus": case "app.foreground": return "bring the app back";
                case "app.relaunch": return "close and reopen the app";
                case "wait": return $"wait {arg} s";
                case "booster.use": return "use a booster";
                case "ad.watch": return "watch a rewarded ad";
                case "iap.buy": return "buy the product";
                case "tutorial.complete": return "finish the tutorial";
                default: return a;
            }
        }

        // ------------------------------------------------------------------ helpers
        IEnumerable<ScenarioExpect> Expects(ValStep st) =>
            _scenario?.steps.FirstOrDefault(s => s.step == st.step)?.expects ?? Enumerable.Empty<ScenarioExpect>();

        IEnumerable<string> PositiveEvents(ValStep st) => Expects(st).Where(x => !IsAbsentEvent(x)).Select(x => x.@event).Distinct();

        /// A step of the picked test case names this event (WP-PICK: a test case still checks a not-tested event).
        bool ScenarioNames(string name) => _scenario != null && _scenario.steps.Any(s => s.expects.Any(x => x.@event == name));

        /// A whole-event "absent" expectation: the event must not come during the step.
        static bool IsAbsentEvent(ScenarioExpect x) => string.IsNullOrEmpty(x.param) && (x.rule ?? "").Trim() == "absent";

        string Source(ValStep st, ScenarioExpect x) =>
            $"scenario {_scenario?.id} step {st.step} ({st.action})" + (string.IsNullOrEmpty(x.note) ? "" : " · " + x.note);

        static ValCheck From(ParamCheck c, string origin) => new ValCheck
        {
            param = c.Param, rule = c.Rule, expected = c.Expected, actual = c.Actual, source = c.Source, row = c.Row, verdict = Word(c.Verdict), detail = c.Detail, origin = origin,
        };

        public static string Word(RuleVerdict v) => v == RuleVerdict.Skip ? "SKIP" : v.ToString().ToUpperInvariant();

        static CapturedEvent ToEvent(string name, ValEventRef r)
        {
            var e = new CapturedEvent { Seq = r.seq, Name = name, Agent = "firebase-path" };
            foreach (var kv in r.@params) e.Params[kv.Key] = kv.Value;
            return e;
        }

        /// Rules inside a session: =event(x@s) reads step s; =elapsed(a,b) uses the step times; =state.* is live.
        sealed class ScenarioContext : IRuleContext
        {
            readonly ValidationEngine _e;
            public ScenarioContext(ValidationEngine e) { _e = e; }

            public string State(string field) => _e._live?.State(field);

            public CapturedEvent EventRef(string name, string step, int beforeSeq)
            {
                if (step != null)
                {
                    var st = _e._s.steps.FirstOrDefault(s => s.step == step);
                    return st != null && st.events.TryGetValue(name, out var r) ? ToEvent(name, r) : null;
                }
                // the latest earlier judged event of that name in this session (the rows survive a relaunch)
                var row = _e._s.rows.LastOrDefault(x => !x.planted && x.@event == name);
                if (row != null) return ToEvent(name, new ValEventRef { seq = row.seq, t = row.t, @params = row.@params });
                return _e._live?.EventRef(name, null, beforeSeq);
            }

            public double? Elapsed(string stepA, string stepB)
            {
                double? At(string s) { var st = _e._s.steps.FirstOrDefault(x => x.step == s); return st?.anchorT ?? st?.currentT; }
                var a = At(stepA.Trim()); var b = At(stepB.Trim());
                return a == null || b == null ? (double?)null : b.Value - a.Value;
            }
        }

        public static string Num(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
    }
}
