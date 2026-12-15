using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace QA.Automation
{
    // WP-UX (SIGNATURE_INDEX section 3.7, UX_AUDIT section 3.6): the rule vocabulary in plain words. The editor's rule
    // picker shows a kind and up to three values instead of the rule text, and every screen shows a rule as a short
    // phrase or a sentence. Compose(Parse(rule)) gives the same rule back for every rule of the vocabulary (SELF-UX-001).
    // No Unity call.

    public enum RuleKind { Any, Exactly, Except, OneOf, Between, NotSent, UniqueId, Json, Pattern, SameAsGame, SameAsEvent, DifferentFromEvent, TimeBetween, NotChecked, Raw }

    /// A rule as the picker holds it: the kind and its values (A, B, C depend on the kind).
    public sealed class RuleChoice
    {
        public RuleKind Kind;
        public string A = "", B = "", C = "";
        public RuleChoice(RuleKind kind, string a = "", string b = "", string c = "") { Kind = kind; A = a ?? ""; B = b ?? ""; C = c ?? ""; }
        public override string ToString() => $"{Kind}({A}|{B}|{C})";
    }

    public static class RuleKinds
    {
        /// The kinds the picker shows first, then the rest under "More kinds".
        public static readonly RuleKind[] Common = { RuleKind.Any, RuleKind.Exactly, RuleKind.OneOf, RuleKind.Between, RuleKind.NotSent, RuleKind.SameAsGame, RuleKind.SameAsEvent };
        public static readonly RuleKind[] More = { RuleKind.UniqueId, RuleKind.Pattern, RuleKind.Except, RuleKind.DifferentFromEvent, RuleKind.TimeBetween, RuleKind.Json, RuleKind.NotChecked, RuleKind.Raw };

        public static string Label(RuleKind k)
        {
            switch (k)
            {
                case RuleKind.Any: return "Any value";
                case RuleKind.Exactly: return "Exactly";
                case RuleKind.Except: return "Anything except";
                case RuleKind.OneOf: return "One of";
                case RuleKind.Between: return "Between";
                case RuleKind.NotSent: return "Not sent";
                case RuleKind.UniqueId: return "A unique ID";
                case RuleKind.Json: return "JSON text";
                case RuleKind.Pattern: return "Matches a pattern";
                case RuleKind.SameAsGame: return "Same as the game shows";
                case RuleKind.SameAsEvent: return "Same as an earlier event";
                case RuleKind.DifferentFromEvent: return "Different from an earlier event";
                case RuleKind.TimeBetween: return "Time between steps";
                case RuleKind.NotChecked: return "Not checked";
                default: return "Rule text (advanced)";
            }
        }

        /// What the value boxes of a kind ask for (empty = no box).
        public static string[] Boxes(RuleKind k)
        {
            switch (k)
            {
                case RuleKind.Exactly: case RuleKind.Except: return new[] { "Value" };
                case RuleKind.OneOf: return new[] { "Values, separated by commas" };
                case RuleKind.Between: return new[] { "From (empty = no limit)", "To (empty = no limit)" };
                case RuleKind.Pattern: return new[] { "Pattern (regular expression)" };
                case RuleKind.SameAsGame: return new[] { "What the game shows (level, hearts, booster.hint, …)" };
                case RuleKind.SameAsEvent: case RuleKind.DifferentFromEvent: return new[] { "Event", "Step (empty = the last one)", "Parameter" };
                case RuleKind.TimeBetween: return new[] { "From step", "To step", "Give or take (seconds)" };
                case RuleKind.Raw: return new[] { "Rule" };
                default: return new string[0];
            }
        }

        static readonly Regex s_event = new Regex(@"^(!?=)event\(([A-Za-z_][\w]*)(?:@([^)]*))?\)\.([A-Za-z_][\w]*)$", RegexOptions.CultureInvariant);
        static readonly Regex s_elapsed = new Regex(@"^=elapsed\(([^,]+),([^)]+)\)(?:~(.+))?$", RegexOptions.CultureInvariant);
        static readonly Regex s_range = new Regex(@"^range:(-?[\d.]*)\.\.(-?[\d.]*)$", RegexOptions.CultureInvariant);

        public static RuleChoice Parse(string rule)
        {
            var r = (rule ?? "").Trim();
            switch (r)
            {
                case "": case "any": return new RuleChoice(RuleKind.Any);
                case "ignore": return new RuleChoice(RuleKind.NotChecked);
                case "absent": return new RuleChoice(RuleKind.NotSent);
                case "uuid": return new RuleChoice(RuleKind.UniqueId);
                case "json": return new RuleChoice(RuleKind.Json);
            }
            if (r.StartsWith("regex:", StringComparison.Ordinal)) return new RuleChoice(RuleKind.Pattern, r.Substring(6));
            if (r.StartsWith("in:", StringComparison.Ordinal)) return new RuleChoice(RuleKind.OneOf, string.Join(", ", r.Substring(3).Split('|')));
            var m = s_range.Match(r);
            if (m.Success) return new RuleChoice(RuleKind.Between, m.Groups[1].Value, m.Groups[2].Value);
            if (r.StartsWith("=state.", StringComparison.Ordinal)) return new RuleChoice(RuleKind.SameAsGame, r.Substring(7));
            m = s_event.Match(r);
            if (m.Success) return new RuleChoice(m.Groups[1].Value == "=" ? RuleKind.SameAsEvent : RuleKind.DifferentFromEvent, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value);
            m = s_elapsed.Match(r);
            if (m.Success) return new RuleChoice(RuleKind.TimeBetween, m.Groups[1].Value.Trim(), m.Groups[2].Value.Trim(), m.Groups[3].Value.Trim());
            if (r.StartsWith("!=", StringComparison.Ordinal)) return new RuleChoice(RuleKind.Except, r.Substring(2));
            if (r.StartsWith("=", StringComparison.Ordinal)) return new RuleChoice(RuleKind.Exactly, r.Substring(1));
            return new RuleChoice(RuleKind.Raw, r);
        }

        public static string Compose(RuleChoice c)
        {
            string a = (c.A ?? "").Trim(), b = (c.B ?? "").Trim(), x = (c.C ?? "").Trim();
            switch (c.Kind)
            {
                case RuleKind.Any: return "any";
                case RuleKind.NotChecked: return "ignore";
                case RuleKind.NotSent: return "absent";
                case RuleKind.UniqueId: return "uuid";
                case RuleKind.Json: return "json";
                case RuleKind.Exactly: return "=" + (c.A ?? "");
                case RuleKind.Except: return "!=" + (c.A ?? "");
                case RuleKind.OneOf: return "in:" + string.Join("|", a.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0));
                case RuleKind.Between: return $"range:{a}..{b}";
                case RuleKind.Pattern: return "regex:" + (c.A ?? "");
                case RuleKind.SameAsGame: return "=state." + a;
                case RuleKind.SameAsEvent: return $"=event({a}{(b.Length > 0 ? "@" + b : "")}).{x}";
                case RuleKind.DifferentFromEvent: return $"!=event({a}{(b.Length > 0 ? "@" + b : "")}).{x}";
                case RuleKind.TimeBetween: return $"=elapsed({a},{b}){(x.Length > 0 ? "~" + x : "")}";
                default: return a;
            }
        }

        /// A short phrase for a list row, e.g. "One of -1, 0, 1", "0 or more", "Exactly “classic”".
        public static string Short(string rule)
        {
            var c = Parse(rule);
            switch (c.Kind)
            {
                case RuleKind.Any: return "Any value";
                case RuleKind.NotChecked: return "Not checked";
                case RuleKind.NotSent: return "Not sent";
                case RuleKind.UniqueId: return "A unique ID";
                case RuleKind.Json: return "JSON text";
                case RuleKind.Exactly: return $"Exactly “{c.A}”";
                case RuleKind.Except: return $"Anything except “{c.A}”";
                case RuleKind.OneOf: return "One of " + c.A;
                case RuleKind.Between: return Range(c.A, c.B, false);
                case RuleKind.Pattern: return IsDigits(c.A) ? "Digits only" : "Matches a pattern";
                case RuleKind.SameAsGame: return $"Same as the game's {QAWords.Field(c.A)}";
                case RuleKind.SameAsEvent: return $"Same as {c.A}{(c.B.Length > 0 ? " (step " + c.B + ")" : "")} {c.C}";
                case RuleKind.DifferentFromEvent: return $"Different from {c.A}{(c.B.Length > 0 ? " (step " + c.B + ")" : "")} {c.C}";
                case RuleKind.TimeBetween: return $"Seconds from step {c.A} to step {c.B}{(c.C.Length > 0 ? " (±" + c.C + ")" : "")}";
                default: return "Rule " + c.A;
            }
        }

        /// A full sentence, e.g. "Must be -1, 0 or 1." (the picker shows it under the boxes).
        public static string Sentence(string rule)
        {
            var c = Parse(rule);
            switch (c.Kind)
            {
                case RuleKind.Any: return "Any value is fine.";
                case RuleKind.NotChecked: return "Not checked: listed as not covered.";
                case RuleKind.NotSent: return "Must not be sent.";
                case RuleKind.UniqueId: return "Must be a unique ID (UUID).";
                case RuleKind.Json: return "Must be JSON text.";
                case RuleKind.Exactly: return $"Must be exactly “{c.A}”.";
                case RuleKind.Except: return $"Must not be “{c.A}”.";
                case RuleKind.OneOf:
                {
                    var v = c.A.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
                    return v.Count == 0 ? "Type at least one value." : v.Count == 1 ? $"Must be {v[0]}." : $"Must be {string.Join(", ", v.Take(v.Count - 1))} or {v.Last()}.";
                }
                case RuleKind.Between: return "Must be " + Range(c.A, c.B, true) + ".";
                case RuleKind.Pattern: return IsDigits(c.A) ? "Must be digits only." : $"Must match the pattern {c.A}.";
                case RuleKind.SameAsGame: return $"Must be the {QAWords.Field(c.A)} shown in the game at that moment.";
                case RuleKind.SameAsEvent: return $"Must be the same as {c.C} of {(c.B.Length > 0 ? c.A + " in step " + c.B : "the last " + c.A)}.";
                case RuleKind.DifferentFromEvent: return $"Must differ from {c.C} of {(c.B.Length > 0 ? c.A + " in step " + c.B : "the last " + c.A)}.";
                case RuleKind.TimeBetween: return $"Must be the seconds between step {c.A} and step {c.B}{(c.C.Length > 0 ? ", give or take " + c.C : "")}.";
                default: return "Rule: " + c.A;
            }
        }

        /// What a rule expects, to follow "expected" (WP-TRUST T1, the same words as the QA Tool's W.ruleExpect):
        /// "classic", "0 or 1", "1 or more", "not sent", "the same ID as game_start in step 1".
        public static string Expect(string rule)
        {
            var c = Parse(rule);
            switch (c.Kind)
            {
                case RuleKind.Any: return "any value";
                case RuleKind.NotChecked: return "not checked";
                case RuleKind.NotSent: return "not sent";
                case RuleKind.UniqueId: return "a unique ID";
                case RuleKind.Json: return "JSON text";
                case RuleKind.Exactly: return c.A;
                case RuleKind.Except: return "anything except " + c.A;
                case RuleKind.OneOf:
                {
                    var v = c.A.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
                    return v.Count <= 1 ? (v.FirstOrDefault() ?? "") : $"{string.Join(", ", v.Take(v.Count - 1))} or {v.Last()}";
                }
                case RuleKind.Between: return Range(c.A, c.B, true);
                case RuleKind.Pattern: return IsDigits(c.A) ? "digits only" : "text matching " + c.A;
                case RuleKind.SameAsGame: return $"the {QAWords.Field(c.A)} the game shows";
                case RuleKind.SameAsEvent: return $"the same {c.C} as {(c.B.Length > 0 ? c.A + " in step " + c.B : "the last " + c.A)}";
                case RuleKind.DifferentFromEvent: return $"a different {c.C} from {(c.B.Length > 0 ? c.A + " in step " + c.B : "the last " + c.A)}";
                case RuleKind.TimeBetween: return $"the seconds from step {c.A} to step {c.B}{(c.C.Length > 0 ? " (give or take " + c.C + ")" : "")}";
                default: return "rule " + c.A;
            }
        }

        static bool IsDigits(string pattern) => pattern == "^[0-9]+$" || pattern == @"^\d+$";

        static string Range(string lo, string hi, bool sentence)
        {
            lo = (lo ?? "").Trim(); hi = (hi ?? "").Trim();
            if (lo.Length > 0 && hi.Length > 0) return sentence ? $"between {lo} and {hi}" : $"Between {lo} and {hi}";
            if (lo.Length > 0) return $"{lo} or more";
            if (hi.Length > 0) return $"{hi} or less";
            return sentence ? "any number" : "Any number";
        }
    }
}
