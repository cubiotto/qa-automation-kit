#if QA_AUTOMATION
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using QA.Automation.UnitTests.Scanner;

namespace QA.Automation.UnitTests.DataDriven
{
    /// UNIT-TRK-004 (WP-U2b, SIGNATURE_INDEX section 10.1): the unit bindings agree with the game code. The tracking
    /// triggers copy each call site's arguments as read at 32176a6; this test compares them with the Code Scanner's
    /// call sites every run, so a binding that went out of date turns red instead of testing an old picture:
    ///  - every place the code sends a tracking-plan event from (a scanner path's first origin) has a trigger;
    ///  - every trigger points to a call site the code still has;
    ///  - every value the scanner knows at that call site (a literal, a constant, or "not sent") is what the
    ///    trigger's event carries. Values the code only computes at runtime are the templates' job.
    public sealed class BindingCrossCheck
    {
        const string Spec = "tracking_plan";
        static IUnitBindings B => ActiveUnitBindings.Current;
        static TrackingPlanSpec Plan() => UnitSpecs.Load<TrackingPlanSpec>(Spec);

        /// One place the code sends an event from, as the scanner sees it.
        public sealed class OriginFact
        {
            public string Event, Origin, Site;                                         // Site = "File.cs:line"
            public Dictionary<string, (bool sent, string value)> Known = new Dictionary<string, (bool, string)>();
            public List<string> Runtime = new List<string>();
        }

        static readonly Regex s_site = new Regex(@"([^/\\(]+\.cs:\d+)\)\s*$");

        public static List<OriginFact> Origins(string eventName)
        {
            var list = new List<OriginFact>();
            foreach (var t in CodeScanner.Scan().Facts.tracking.Where(x => x.@event == eventName))
                foreach (var p in t.paths)
                {
                    var o = p.origins.FirstOrDefault() ?? t.where;
                    var m = s_site.Match(o);
                    var f = new OriginFact { Event = eventName, Origin = o, Site = m.Success ? m.Groups[1].Value : o };
                    foreach (var kv in p.@params)
                    {
                        var v = kv.Value;
                        var runtime = (v.how ?? "").StartsWith("runtime") || (v.value ?? "").StartsWith("(runtime");
                        if (v.sent == "no") f.Known[kv.Key] = (false, null);
                        else if (v.sent == "yes" && !runtime) f.Known[kv.Key] = (true, Unquote(v.value));
                        else f.Runtime.Add(kv.Key);
                    }
                    list.Add(f);
                }
            return list;
        }

        static string Unquote(string s) => s != null && s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"' ? s.Substring(1, s.Length - 2) : s;

        /// The comparison itself: pure, so the controls can plant into a copy of the scanner's facts.
        public static List<string> Compare(string eventName, List<OriginFact> origins, IReadOnlyList<TrackingTrigger> triggers, System.Func<TrackingTrigger, CapturedEvent> fire, List<string> notes)
        {
            var problems = new List<string>();
            foreach (var o in origins.Where(o => !triggers.Any(t => t.Origin == o.Site)))
                problems.Add($"the code sends {eventName} from {o.Origin}, and no unit trigger binds it: the bindings are out of date (add a trigger in the bindings)");
            foreach (var t in triggers.Where(t => !origins.Any(o => o.Site == t.Origin)))
                problems.Add($"trigger {t} points to {t.Origin}, but the code has no call site there that sends {eventName}: the bindings are out of date");
            foreach (var o in origins)
                foreach (var t in triggers.Where(t => t.Origin == o.Site))
                {
                    var e = fire(t);
                    if (e == null) { problems.Add($"trigger {t}: no {eventName} event to compare with the code at {o.Site}"); continue; }
                    var same = 0;
                    foreach (var kv in o.Known)
                    {
                        var present = e.Params.TryGetValue(kv.Key, out var value);
                        var actual = present ? RuleEvaluator.Format(value) : "(absent)";
                        var code = kv.Value.sent ? kv.Value.value : "(not sent)";
                        if (kv.Value.sent != present || (present && !RuleEvaluator.SameValue(actual, kv.Value.value)))
                            problems.Add($"{kv.Key} at {o.Site}: the code sends {code} (Code Scanner) but trigger {t.Id} sends {actual}: the binding is out of date, or the call site changed");
                        else same++;
                    }
                    notes.Add($"{t.Id} = {o.Origin}: {same}/{o.Known.Count} known values equal{(o.Runtime.Count > 0 ? $"; computed at runtime (judged by the templates): {string.Join(", ", o.Runtime)}" : "")}");
                }
            return problems;
        }

        static void Judge(string eventName, List<OriginFact> origins, string what)
        {
            var notes = new List<string>(); var fired = new Dictionary<string, CapturedEvent>(); var setup = new List<string>();
            CapturedEvent Fire(TrackingTrigger t)
            {
                if (fired.TryGetValue(t.Id, out var e)) return e;
                var sent = TrackingTemplate.Fire(t, out var game, setup);
                using (game) e = sent.LastOrDefault();
                return fired[t.Id] = e;
            }
            var problems = Compare(eventName, origins, B.TrackingTriggers(eventName), Fire, notes);
            notes.Add($"{origins.Count} call site(s) in the code, {B.TrackingTriggers(eventName).Count} trigger(s)");
            UnitCases.Judge(what, setup.Concat(problems).ToList(), notes);
        }

        // ------------------------------------------------------------------ cases
        public static IEnumerable<TestCaseData> Events()
        {
            // WP-PICK: an unticked event is not tested; an event no trigger binds at all (e.g. one just picked from the game
            // code) has no unit test yet: not runnable (T-003), not red. A missing trigger next to others is still red.
            foreach (var e in Plan().events.Where(e => !e.notTested))
                yield return B.TrackingTriggers(e.name).Count == 0
                    ? UnitCases.NotRunnable("UNIT-TRK-004", Spec, e.row, $"{e.name} bindings = code", "T-003", "no unit trigger binds this event yet", e.name)
                    : UnitCases.Case("UNIT-TRK-004", Spec, e.row, $"{e.name} bindings = code", null, e.name);
        }

        [TestCaseSource(nameof(Events))]
        public void BindingsMatchTheCode(string eventName) =>
            Judge(eventName, Origins(eventName), $"{UnitSpecs.Name(Spec, Plan().Event(eventName).row)} {eventName} bindings");

        /// Negative controls (RULES R8.2): a known value changed at one call site, and a call site no trigger binds.
        /// The targets are picked when the control runs, so building the test list doesn't run the scanner.
        public static IEnumerable<TestCaseData> Controls()
        {
            yield return UnitCases.Control("UNIT-TRK-904", "code facts: the first known value at the first call site that has one is changed (drift)", "drift");
            yield return UnitCases.Control("UNIT-TRK-905", "code facts: a call site QA.Planted.cs:1 that no trigger binds", "unbound");
        }

        [TestCaseSource(nameof(Controls))]
        public void Control(string kind)
        {
            var events = Plan().events.Where(e => !e.notTested && B.TrackingTriggers(e.name).Count > 0).Select(e => e.name).ToList();
            string eventName; List<OriginFact> origins;
            if (kind == "drift")
            {
                eventName = events.First(n => Origins(n).Any(o => o.Known.Values.Any(k => k.sent)));
                origins = Origins(eventName);
                var o = origins.First(x => x.Known.Values.Any(k => k.sent));
                var key = o.Known.First(k => k.Value.sent).Key;
                o.Known[key] = (true, "qa.planted");
            }
            else
            {
                eventName = events.First();
                origins = Origins(eventName);
                origins.Add(new OriginFact { Event = eventName, Origin = "QA.Planted (Assets/QA.Planted.cs:1)", Site = "QA.Planted.cs:1" });
            }
            Judge(eventName, origins, $"control {kind} {eventName}");
        }
    }
}
#endif
