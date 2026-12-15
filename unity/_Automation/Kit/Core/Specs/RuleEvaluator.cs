using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace QA.Automation
{
    public enum RuleVerdict { Pass, Fail, Warn, Skip }

    public sealed class RuleResult
    {
        public RuleVerdict Verdict; public string Expected; public string Actual; public string Detail;
        public static RuleResult Of(RuleVerdict v, string expected, string actual, string detail = null) => new RuleResult { Verdict = v, Expected = expected, Actual = actual, Detail = detail };
    }

    /// What a rule may refer to besides the value itself (SIGNATURE_INDEX section 5.1).
    public interface IRuleContext
    {
        /// "=state.<field>": the game adapter's snapshot value, or null when unknown.
        string State(string field);
        /// "=event(<name>[@<step>]).<param>": the scenario step's event, or the latest earlier one of that name.
        CapturedEvent EventRef(string name, string step, int beforeSeq);
        /// "=elapsed(<a>,<b>)": seconds between two scenario steps, or null outside a scenario.
        double? Elapsed(string stepA, string stepB);
    }

    /// Live context: the adapter snapshot and the event probe. No scenario, so elapsed rules are skipped.
    public sealed class LiveRuleContext : IRuleContext
    {
        public string State(string field)
        {
            var v = QAGame.Adapter?.Driver.Snapshot()[field];
            return v == null ? null : RuleEvaluator.Format(v);
        }

        public CapturedEvent EventRef(string name, string step, int beforeSeq) =>
            QAProbes.Events.Last(2000).Where(e => e.Seq < beforeSeq && e.Name == name && EventValidator.IsJudged(e)).LastOrDefault();

        public double? Elapsed(string stepA, string stepB) => null;
    }

    /// The rule vocabulary (SIGNATURE_INDEX section 5.1), exactly:
    /// any, ignore, absent, uuid, json; =v, !=v; in:a|b; range:min..max (either end open); regex:re;
    /// =state.field; =event(name[@step]).param and != of it; =elapsed(a,b)[~tolerance].
    /// Values compare as numbers when both sides are numbers, else as exact strings.
    public static class RuleEvaluator
    {
        static readonly Regex s_eventRef = new Regex(@"^event\((?<name>[A-Za-z0-9_]+)(@(?<step>[^)]+))?\)\.(?<param>[A-Za-z0-9_]+)$", RegexOptions.CultureInvariant);
        static readonly Regex s_elapsed = new Regex(@"^elapsed\((?<a>[^,]+),(?<b>[^)]+)\)(~(?<tol>[0-9.]+))?$", RegexOptions.CultureInvariant);

        public static string Format(object v)
        {
            switch (v)
            {
                case null: return null;
                case string s: return s;
                case bool b: return b ? "True" : "False";
                case double d: return d.ToString("R", CultureInfo.InvariantCulture);
                case float f: return ((double)f).ToString("R", CultureInfo.InvariantCulture);
                case IFormattable fm: return fm.ToString(null, CultureInfo.InvariantCulture);
                default: return v.ToString();
            }
        }

        static bool Num(string s, out double d) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d);

        public static bool SameValue(string a, string b)
        {
            if (a == null || b == null) return a == b;
            if (Num(a, out var x) && Num(b, out var y)) return Math.Abs(x - y) < 1e-9;
            return string.Equals(a, b, StringComparison.Ordinal);
        }

        /// Null when the rule is valid, else what is wrong (for the Validator's editor, WP-V3).
        public static string Check(string rule)
        {
            if (string.IsNullOrWhiteSpace(rule)) return null;
            rule = rule.Trim();
            switch (rule) { case "any": case "ignore": case "absent": case "uuid": case "json": return null; }
            if (rule.StartsWith("in:")) return rule.Length > 3 ? null : "in: needs values, e.g. in:0|1";
            if (rule.StartsWith("range:"))
            {
                var parts = rule.Substring(6).Split(new[] { ".." }, StringSplitOptions.None);
                if (parts.Length != 2) return "range needs min..max (either end may be empty)";
                foreach (var p in parts) if (p.Length > 0 && !Num(p, out _)) return $"range bound '{p}' is not a number";
                return null;
            }
            if (rule.StartsWith("regex:"))
            {
                try { new Regex(rule.Substring(6)); return null; } catch (ArgumentException e) { return "bad regex: " + e.Message; }
            }
            var target = rule.StartsWith("!=") ? rule.Substring(2) : rule.StartsWith("=") ? rule.Substring(1) : null;
            if (target == null) return $"unknown rule '{rule}' (use any, ignore, absent, uuid, json, =v, !=v, in:, range:, regex:)";
            if (target.StartsWith("state.")) return target.Length > 6 ? null : "state. needs a field";
            if (target.StartsWith("event(")) return s_eventRef.IsMatch(target) ? null : "event reference must look like event(name@step).param";
            if (target.StartsWith("elapsed(")) return rule.StartsWith("=") && s_elapsed.IsMatch(target) ? null : "elapsed must look like =elapsed(a,b)~2";
            return null;                                                         // =literal
        }

        public static RuleResult Evaluate(string rule, bool present, object value, IRuleContext ctx, int eventSeq = int.MaxValue)
        {
            rule = (rule ?? "").Trim();
            var actual = present ? Format(value) : "(absent)";
            if (rule.Length == 0) return RuleResult.Of(RuleVerdict.Pass, "(no rule)", actual);
            if (rule == "ignore") return RuleResult.Of(RuleVerdict.Pass, "ignore", actual);
            if (rule == "absent") return RuleResult.Of(present ? RuleVerdict.Fail : RuleVerdict.Pass, "absent", actual);
            var bad = Check(rule);
            if (bad != null) return RuleResult.Of(RuleVerdict.Fail, rule, actual, "invalid rule: " + bad);
            if (!present) return RuleResult.Of(RuleVerdict.Fail, Describe(rule), actual, "value missing");
            var v = Format(value) ?? "";

            if (rule == "any") return RuleResult.Of(RuleVerdict.Pass, "any value", v);
            if (rule == "uuid") return RuleResult.Of(Guid.TryParse(v, out _) ? RuleVerdict.Pass : RuleVerdict.Fail, "a UUID", v);
            if (rule == "json")
            {
                try { JToken.Parse(v); return RuleResult.Of(RuleVerdict.Pass, "JSON", v); }
                catch { return RuleResult.Of(RuleVerdict.Fail, "JSON", v, "not valid JSON"); }
            }
            if (rule.StartsWith("in:"))
            {
                var options = rule.Substring(3).Split('|');
                return RuleResult.Of(options.Any(o => SameValue(o, v)) ? RuleVerdict.Pass : RuleVerdict.Fail, "one of " + string.Join(", ", options), v);
            }
            if (rule.StartsWith("range:"))
            {
                var parts = rule.Substring(6).Split(new[] { ".." }, StringSplitOptions.None);
                if (!Num(v, out var x)) return RuleResult.Of(RuleVerdict.Fail, rule.Substring(6), v, "not a number");
                var okMin = parts[0].Length == 0 || (Num(parts[0], out var min) && x >= min);
                var okMax = parts[1].Length == 0 || (Num(parts[1], out var max) && x <= max);
                return RuleResult.Of(okMin && okMax ? RuleVerdict.Pass : RuleVerdict.Fail, "in " + rule.Substring(6), v);
            }
            if (rule.StartsWith("regex:"))
            {
                var re = rule.Substring(6);
                return RuleResult.Of(Regex.IsMatch(v, re, RegexOptions.CultureInvariant) ? RuleVerdict.Pass : RuleVerdict.Fail, "matches " + re, v);
            }

            var negate = rule.StartsWith("!=");
            var target = negate ? rule.Substring(2) : rule.Substring(1);
            string expected; string label;
            if (target.StartsWith("state."))
            {
                var field = target.Substring(6);
                expected = ctx?.State(field);
                label = $"state.{field}";
                if (expected == null) return RuleResult.Of(RuleVerdict.Skip, label, v, $"state.{field} is unknown here");
                label += " = " + expected;
            }
            else if (target.StartsWith("event("))
            {
                var m = s_eventRef.Match(target);
                var name = m.Groups["name"].Value; var step = m.Groups["step"].Success ? m.Groups["step"].Value : null; var param = m.Groups["param"].Value;
                var other = ctx?.EventRef(name, step, eventSeq);
                label = $"event({name}{(step != null ? "@" + step : "")}).{param}";
                if (other == null) return RuleResult.Of(RuleVerdict.Fail, label, v, $"no earlier '{name}' event to compare with");
                expected = other.Params.TryGetValue(param, out var ov) ? Format(ov) : null;
                if (expected == null) return RuleResult.Of(RuleVerdict.Fail, label, v, $"'{name}' #{other.Seq} has no '{param}'");
                label += $" = {expected} (#{other.Seq})";
            }
            else if (target.StartsWith("elapsed("))
            {
                var m = s_elapsed.Match(target);
                var secs = ctx?.Elapsed(m.Groups["a"].Value, m.Groups["b"].Value);
                var tol = m.Groups["tol"].Success && Num(m.Groups["tol"].Value, out var t) ? t : 0;
                if (secs == null) return RuleResult.Of(RuleVerdict.Skip, target, v, "elapsed time needs a scenario with those steps");
                if (!Num(v, out var got)) return RuleResult.Of(RuleVerdict.Fail, target, v, "not a number");
                var ok = Math.Abs(got - secs.Value) <= tol;
                return RuleResult.Of(ok ? RuleVerdict.Pass : RuleVerdict.Fail, $"{Math.Round(secs.Value, 1).ToString(CultureInfo.InvariantCulture)} ± {tol.ToString(CultureInfo.InvariantCulture)} s", v);
            }
            else { expected = target; label = target; }

            var same = SameValue(expected, v);
            return RuleResult.Of(same != negate ? RuleVerdict.Pass : RuleVerdict.Fail, (negate ? "not " : "") + label, v);
        }

        static string Describe(string rule) => rule == "any" ? "any value" : rule;
    }

    public sealed class ParamCheck
    {
        public string Param, Rule, Expected, Actual, Source, Row, Detail;
        public RuleVerdict Verdict;
        public override string ToString() => $"{Param}: {Verdict.ToString().ToUpperInvariant()} expected {Expected} but was {Actual}{(Detail != null ? " (" + Detail + ")" : "")}";
    }

    public sealed class EventVerdict
    {
        public int Seq; public float T; public string Event; public string Screen;
        public string Verdict;                                   // PASS | FAIL | UNEXPECTED | NOT TESTED (WP-PICK)
        public string Detail;                                    // why NOT TESTED
        public List<ParamCheck> Checks = new List<ParamCheck>();
        public List<ParamCheck> Limits = new List<ParamCheck>();
        public List<string> Unexpected = new List<string>();     // params not in the spec
        public IEnumerable<ParamCheck> Failed => Checks.Concat(Limits).Where(c => c.Verdict == RuleVerdict.Fail);
        public override string ToString() =>
            $"#{Seq} {Event} {Verdict}" + (Failed.Any() ? ": " + string.Join("; ", Failed.Select(c => c.ToString())) : "") +
            (Unexpected.Count > 0 ? $" | not in the plan: {string.Join(", ", Unexpected)}" : "");
    }

    /// Judges one captured event against its event spec (RULES R15.7).
    public static class EventValidator
    {
        /// Only real game events through the Firebase path are judged: the UA recorder sees the same events again,
        /// "(…)" entries are non-event calls, and qa_* events are our own probes. Planted events (the Validator's
        /// self-test and qa.val.plant) carry qa_planted.
        public static bool IsJudged(CapturedEvent e) => IsJudged(e, null);

        /// WP-PICK: an event the catalog says goes to Adjust only never reaches the Firebase path, so its UA copy is
        /// the one judged.
        public static bool IsJudged(CapturedEvent e, EventCatalog catalog) =>
            e != null && !string.IsNullOrEmpty(e.Name) && !e.Name.StartsWith("(") && !e.Name.StartsWith("qa_") &&
            !e.Params.ContainsKey(QAValidator.PlantedParam) &&
            (e.Agent == "firebase-path" || (e.Agent == "ua" && catalog != null && catalog.UaOnly(e.Name)));

        public const string NotTested = "NOT TESTED";

        /// WP-PICK (D-063, D-064): NOT TESTED when the QA unticked the event, or when it isn't in the plan but the game
        /// code sends it (the catalog): no checks and no Extra. An event outside the catalog stays Extra.
        public static EventVerdict Validate(CapturedEvent e, TrackingPlanSpec plan, IRuleContext ctx, EventCatalog catalog = null)
        {
            var v = new EventVerdict { Seq = e.Seq, T = e.T, Event = e.Name, Screen = e.Screen };
            var spec = plan?.Event(e.Name);
            var inCatalog = catalog?.Find(e.Name);
            if ((spec != null && spec.notTested) || (spec == null && inCatalog != null))
            {
                v.Verdict = NotTested;
                v.Detail = spec != null ? "Not tested: unticked in the expected results" : $"Not tested: in the game code ({inCatalog.name}), not picked";
                return v;
            }
            v.Limits.AddRange(FirebaseLimits.Check(e));
            if (spec == null)
            {
                v.Verdict = v.Limits.Any(l => l.Verdict == RuleVerdict.Fail) ? "FAIL" : "UNEXPECTED";
                v.Unexpected.Add("(event not in the plan)");
                return v;
            }
            foreach (var p in spec.@params)
            {
                var present = e.Params.TryGetValue(p.name, out var value);
                var matching = (p.conditions ?? new List<ParamCondition>())
                    .Where(c => c.when != null && e.Params.TryGetValue(c.when.param ?? "", out var wv) && RuleEvaluator.SameValue(RuleEvaluator.Format(wv), c.when.equals)).ToList();
                var rules = matching.Count > 0 ? matching.Select(c => (rule: c.then, why: c.ToString())).ToList() : new List<(string rule, string why)> { (p.rule, null) };
                foreach (var (rule, why) in rules)
                {
                    var src = string.Join(" · ", new[] { p.source, p.row, why }.Where(s => !string.IsNullOrEmpty(s)));
                    RuleResult r;
                    if (!present && !p.required && rule != "absent") r = RuleResult.Of(RuleVerdict.Pass, "(optional)", "(absent)");
                    else r = RuleEvaluator.Evaluate(rule, present, value, ctx, e.Seq);
                    if (present && r.Verdict != RuleVerdict.Fail) { var typeError = TypeError(p.type, value); if (typeError != null) r = RuleResult.Of(RuleVerdict.Fail, p.type, RuleEvaluator.Format(value), typeError); }
                    v.Checks.Add(new ParamCheck { Param = p.name, Rule = rule, Expected = r.Expected, Actual = r.Actual, Source = src, Row = p.row, Verdict = r.Verdict, Detail = r.Detail });
                }
            }
            var known = new HashSet<string>(spec.@params.Select(p => p.name));
            v.Unexpected.AddRange(e.Params.Keys.Where(k => !known.Contains(k)).OrderBy(k => k, StringComparer.Ordinal));
            v.Verdict = v.Failed.Any() ? "FAIL" : v.Unexpected.Count > 0 ? "UNEXPECTED" : "PASS";
            return v;
        }

        /// Types as the Firebase agent sends them (KB section 11.2): integral -> long, float -> double, else string.
        static string TypeError(string type, object value)
        {
            switch ((type ?? "").Trim().ToLowerInvariant())
            {
                case "": return null;
                case "long": return value is long || value is int ? null : $"type long expected, was {Kind(value)}";
                case "double": return value is double || value is float || value is long || value is int ? null : $"type double expected, was {Kind(value)}";
                case "string": return value is string ? null : $"type string expected, was {Kind(value)}";
                case "bool": return value is bool || (value is string s && (s == "True" || s == "False")) ? null : $"type bool expected, was {Kind(value)}";
                default: return null;
            }
        }

        static string Kind(object v) => v is long || v is int ? "long" : v is double || v is float ? "double" : v is string ? "string" : v?.GetType().Name ?? "null";
    }

    /// Firebase Analytics limits (KB section 11.2, REPORT_FORMATS section 8.2).
    public static class FirebaseLimits
    {
        static readonly Regex s_name = new Regex("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);
        static readonly string[] s_reserved = { "firebase_", "google_", "ga_" };

        public static List<ParamCheck> Check(CapturedEvent e)
        {
            var list = new List<ParamCheck>();
            void Fail(string what, string expected, string actual) => list.Add(new ParamCheck { Param = what, Expected = expected, Actual = actual, Verdict = RuleVerdict.Fail, Source = "Firebase limits (KB §11.2)" });
            if (e.Name.Length > 40) Fail("(event name)", "≤ 40 characters", e.Name.Length.ToString(CultureInfo.InvariantCulture));
            if (!s_name.IsMatch(e.Name)) Fail("(event name)", "[A-Za-z][A-Za-z0-9_]*", e.Name);
            if (s_reserved.Any(p => e.Name.StartsWith(p, StringComparison.Ordinal))) Fail("(event name)", "no reserved prefix", e.Name);
            if (e.Params.Count > 25) Fail("(params)", "≤ 25", e.Params.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var kv in e.Params)
            {
                if (kv.Key.Length > 40) Fail(kv.Key, "param name ≤ 40 characters", kv.Key.Length.ToString(CultureInfo.InvariantCulture));
                if (s_reserved.Any(p => kv.Key.StartsWith(p, StringComparison.Ordinal))) Fail(kv.Key, "no reserved prefix", kv.Key);
                if (kv.Value is string s && s.Length >= 100)
                    list.Add(new ParamCheck { Param = kv.Key, Expected = "string < 100 characters", Actual = $"{s.Length} characters", Verdict = RuleVerdict.Warn, Source = "Firebase limits (KB §11.2)", Detail = "probably truncated to 100" });
            }
            return list;
        }
    }
}
