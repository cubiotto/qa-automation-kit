using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace QA.Automation
{
    /// WP-UX (SIGNATURE_INDEX section 3.7): every word a person reads on the phone goes through here, in the QA terms
    /// the owner approved (UX_AUDIT.md section 3, D-060). Codes stay in files and logs; screens show these words.
    /// Game-specific display names (features, state fields) come from the adapter through Names (RULES R12.1).
    public static class QAWords
    {
        /// Display names the game adapter adds, e.g. "booster.hint" → "Hint booster".
        public static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.Ordinal);

        public static string Verdict(string code)
        {
            switch (code)
            {
                case "PASS": return "Passed";
                case "FAIL": return "Failed";
                case "PENDING": return "Waiting";
                case "NOT SEEN": return "Not checked this time";
                case "UNEXPECTED": return "Extra";
                case "NOT TESTED": return "Not tested";                      // WP-PICK: in the game code, not picked (quiet)
                case "SKIPPED": case "SKIP": return "Skipped";
                case "KNOWN": return "Known bug";
                case "INCOMPLETE": return "Not finished";
                case "RUNNING": return "Running";
                case "ABORTED": return "Stopped";
                case "WARN": return "Warning";
                default: return string.IsNullOrEmpty(code) ? "" : code.Substring(0, 1) + code.Substring(1).ToLowerInvariant();
            }
        }

        /// Rich-text colour of a verdict word (readable on the dark cards).
        public static string VerdictHex(string code)
        {
            switch (code)
            {
                case "PASS": return "#8EE6B0";
                case "FAIL": return "#FF9C8F";
                case "UNEXPECTED": case "KNOWN": case "INCOMPLETE": case "ABORTED": case "PENDING": case "WARN": return "#F2C14E";
                case "RUNNING": return "#7FB0FF";
                default: return "#C3CCD6";
            }
        }

        public static string SpecTitle(string name)
        {
            switch (name)
            {
                case "tracking_plan": return "Tracking events";
                case "unlock_flow": return "Feature unlocks";
                case "iap_spec": return "In-app purchases";
                case "level_spec": return "Levels";
                case "test_settings": return "Test settings";
                default: return name;
            }
        }

        /// Where the expected results in use come from: "From this build · v0", "Edited on this phone · v3".
        public static string Origin(string name)
        {
            var t = SpecStore.Text(name);
            if (t == null) return "Missing (this build has none)";
            var rev = SpecStore.Revision(name);
            switch (SpecStore.BaseState(name))
            {
                case SpecBase.Baked: case SpecBase.Current: return $"From this build · v{rev}";   // Current = an unedited copy of the build's
                case SpecBase.Newer: return $"Synced from the PC · v{rev}";
                case SpecBase.NewerEdited: return $"Edited on this phone · v{rev} · not synced yet";
                case SpecBase.StaleEdited: return $"Edited on this phone · v{rev} · on older expected results than this build";
                case SpecBase.Unknown: return $"Edited on this phone · v{rev} · made before syncing existed";
                default: return $"Edited on this phone · v{rev} · not synced yet";
            }
        }

        /// "screen.gameplay" → "Gameplay screen", "popup.win" → "Win popup".
        public static string Screen(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            if (Names.TryGetValue(id, out var n)) return n;
            var dot = id.IndexOf('.');
            var kind = dot > 0 ? id.Substring(0, dot) : "";
            var rest = (dot > 0 ? id.Substring(dot + 1) : id).Replace('_', ' ');
            rest = rest.Length > 0 ? char.ToUpperInvariant(rest[0]) + rest.Substring(1) : rest;
            return kind == "screen" ? rest + " screen" : kind == "popup" ? rest + " popup" : rest;
        }

        /// A scenario step as an instruction: "Start a level", "Win the level", "Leave the app".
        public static string Step(string action)
        {
            var a = (action ?? "").Trim();
            var head = a.Split(' ')[0];
            var arg = a.Length > head.Length ? a.Substring(head.Length).Trim() : "";
            switch (head)
            {
                case "level.load": return arg == "N" || arg == "" ? "Start the level (tap Play)" : $"Start level {arg}";
                case "level.win": return "Win the level";
                case "level.lose": return "Lose the level (run out of lives)";
                case "level.restart": return "Restart the level";
                case "level.resume": return "Tap Play to go back into the level";
                case "level.abandon": case "home.back": return "Go Back to Home from the level";
                case "app.unfocus": case "app.background": return "Leave the app (Home button)";
                case "app.focus": case "app.foreground": return "Come back to the app";
                case "app.relaunch": return "Close the app and open it again";
                case "wait": return $"Wait {arg} s";
                case "booster.use": return "Use a booster";
                case "ad.watch": return "Watch a rewarded ad";
                case "iap.buy": return "Buy the product";
                case "tutorial.complete": return "Finish the tutorial";
                default: return a;
            }
        }

        /// A step in a short list: "Start", "Win", "Leave the app".
        public static string StepShort(string action)
        {
            switch ((action ?? "").Trim().Split(' ')[0])
            {
                case "level.load": return "Start a level";
                case "level.win": return "Win";
                case "level.lose": return "Lose";
                case "level.restart": return "Restart";
                case "level.resume": return "Resume";
                case "level.abandon": case "home.back": return "Back to Home";
                case "app.unfocus": case "app.background": return "Leave the app";
                case "app.focus": case "app.foreground": return "Come back";
                case "app.relaunch": return "Reopen the app";
                default: return Step(action);
            }
        }

        /// A test case's start state in words: "a level played for the first time".
        public static string StartState(string fixture)
        {
            switch ((fixture ?? "").Trim())
            {
                case "": return "the game as it is";
                case "level_N_first_play": return "a level played for the first time";
                case "fresh_install": return "a fresh install";
                default: return fixture.Replace('_', ' ');
            }
        }

        public static string Feature(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            if (Names.TryGetValue(id, out var n)) return n;
            if (id.EndsWith(".label", StringComparison.Ordinal)) return Feature(id.Substring(0, id.Length - 6)) + " lock label";
            if (id.StartsWith("popup.", StringComparison.Ordinal) || id.StartsWith("screen.", StringComparison.Ordinal)) return Screen(id);   // "popup.win" → "Win popup" (as words.js)
            if (id.StartsWith("tut.", StringComparison.Ordinal))      // "tut.booster_hint" → "Hint booster tutorial" (same as words.js)
            {
                var t = id.Substring(4); var u = t.IndexOf('_'); var f = u < 0 ? t : t.Substring(0, u) + "." + t.Substring(u + 1);
                var name = Names.TryGetValue(f, out var fn) ? fn : t.Replace('_', ' ');
                return char.ToUpperInvariant(name[0]) + name.Substring(1) + " tutorial";
            }
            return id;
        }

        // Feature unlocks by kind (owner 2026-10-07: "all boosters in the same place, ads in the same place"); same as words.js.
        static readonly (string prefix, string name)[] s_groups = { ("booster", "Boosters"), ("ads", "Ads"), ("guide", "Guides"), ("tut", "Tutorials"), ("popup", "Screens and popups") };

        /// The feature a label or a tutorial belongs to: "booster.hint.label" and "tut.booster_hint" → "booster.hint".
        public static string FeatureBase(string id)
        {
            var s = id ?? "";
            if (s.EndsWith(".label", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 6);
            if (s.StartsWith("tut.", StringComparison.Ordinal))
            {
                var t = s.Substring(4); var u = t.IndexOf('_');
                if (u > 0 && t.Substring(0, u) != "tut" && s_groups.Any(g => g.prefix == t.Substring(0, u))) return t.Substring(0, u) + "." + t.Substring(u + 1);
            }
            return s;
        }

        /// The kind a feature is listed under, and its place: Boosters, Ads, Guides, Tutorials, Screens and popups, others.
        /// The adapter may name a kind with Names["group.&lt;prefix&gt;"].
        public static (string key, string name, int order) FeatureGroup(string id)
        {
            var prefix = FeatureBase(id).Split('.')[0];
            var key = prefix == "screen" ? "popup" : prefix;
            var i = Array.FindIndex(s_groups, g => g.prefix == key);
            var name = Names.TryGetValue("group." + prefix, out var n) ? n : i >= 0 ? s_groups[i].name : prefix.Length > 0 ? char.ToUpperInvariant(prefix[0]) + prefix.Substring(1) : prefix;
            return (key, name, i >= 0 ? i : s_groups.Length);
        }

        // ------------------------------------------------------------------ compact report (WP-UX step 9b, owner 2026-10-07)

        /// Level numbers as ranges: [1,2,3,5] → "1–3, 5".
        public static string Levels(IEnumerable<int> levels)
        {
            var a = new SortedSet<int>(levels ?? new int[0]).ToArray(); var parts = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                var j = i; while (j + 1 < a.Length && a[j + 1] == a[j] + 1) j++;
                parts.Add(j > i ? $"{a[i]}–{a[j]}" : a[i].ToString(CultureInfo.InvariantCulture)); i = j;
            }
            return string.Join(", ", parts);
        }

        /// What something was, level by level: "locked at 1–2 · usable at 3–5"; one value for every level → just the value.
        public static string ValueRuns(IEnumerable<(int level, string value)> checks)
        {
            var runs = new List<(string v, List<int> levels)>(); var seen = new HashSet<string>();
            foreach (var c in checks.OrderBy(c => c.level))
            {
                if (!seen.Add(c.level + "|" + c.value)) continue;
                if (runs.Count > 0 && runs[runs.Count - 1].v == c.value) runs[runs.Count - 1].levels.Add(c.level);
                else runs.Add((c.value, new List<int> { c.level }));
            }
            if (runs.Count == 0) return "";
            return runs.Select(r => r.v).Distinct().Count() == 1 ? runs[0].v : string.Join(" · ", runs.Select(r => $"{r.v} at {Levels(r.levels)}"));
        }

        /// Why an unlock check was not passed, in a few words: its reason without timings or code hints; when the reason
        /// only says "code says X, screen shows Y" (or a failure has none), what differed from the expected value.
        public static string UnlockReason(string verdict, string detail, string expected, string code, string screen)
        {
            if (verdict == "PASS") return "";
            var s = verdict == "FAIL" ? "" : (NoCode(System.Text.RegularExpressions.Regex.Replace(detail ?? "", @"\s*·\s*settled at [\d.]+ s", "")) ?? "").Trim();
            if (s.Length > 0 && !(s.StartsWith("code says ", StringComparison.Ordinal) && s.Contains(", screen shows "))) return s;
            var parts = new List<string>();
            if ((screen ?? "nothing") != expected) parts.Add("the screen showed " + (screen ?? "nothing"));
            if (!string.IsNullOrEmpty(code) && code != expected) parts.Add("the game rule said " + code);
            return string.Join(", ", parts);
        }

        static readonly System.Text.RegularExpressions.Regex s_nsEvent = new System.Text.RegularExpressions.Regex(@"^event (\S+) \(free play: never sent in this session\)$");
        static readonly System.Text.RegularExpressions.Regex s_nsTut = new System.Text.RegularExpressions.Regex(@"^tutorial (\S+): level (\d+) was not entered in this session$");
        static readonly System.Text.RegularExpressions.Regex s_nsUnlock = new System.Text.RegularExpressions.Regex(@"^unlock (\S+): no checkpoint judged it in this session(?: \(it unlocks at level (\d+)\))?$");
        static readonly System.Text.RegularExpressions.Regex s_nsProbe = new System.Text.RegularExpressions.Regex(@"^unlock (\S+): no probe reads it in this game$");

        /// The "Not checked this time" lines in plain words (same as pages.js notSeenLines): events never sent on one line,
        /// unlocks as what to play; a feature that has rows in the report (only skipped) points to them instead.
        public static List<string> NotSeenLines(IEnumerable<string> whats, ICollection<string> featuresWithRows)
        {
            var events = new List<string>(); var lines = new List<string>();
            foreach (var w in whats ?? new string[0])
            {
                System.Text.RegularExpressions.Match m;
                if ((m = s_nsEvent.Match(w ?? "")).Success) events.Add(m.Groups[1].Value);
                else if ((m = s_nsTut.Match(w)).Success) lines.Add($"{Feature(m.Groups[1].Value)}: play level {m.Groups[2].Value} to check it");
                else if ((m = s_nsUnlock.Match(w)).Success)
                    lines.Add(featuresWithRows != null && featuresWithRows.Contains(m.Groups[1].Value) ? $"{Feature(m.Groups[1].Value)}: only skipped this time (see Feature unlocks)"
                              : m.Groups[2].Success ? $"{Feature(m.Groups[1].Value)}: play level {m.Groups[2].Value} or later to check it" : $"{Feature(m.Groups[1].Value)}: not reached in this check");
                else if ((m = s_nsProbe.Match(w)).Success) lines.Add($"{Feature(m.Groups[1].Value)}: the tool can't read it in this game");
                else lines.Add(NoCode(w));
            }
            if (events.Count > 0) lines.Insert(0, (events.Count == 1 ? "Event not sent: " : "Events not sent: ") + string.Join(", ", events));
            return lines;
        }

        /// A game state field for "=state.<field>" rules: "level", "hearts", "hint boosters".
        public static string Field(string id) => string.IsNullOrEmpty(id) ? "" : Names.TryGetValue("state." + id, out var n) ? n : id.Replace('.', ' ').Replace('_', ' ');

        /// Seconds into a session as a clock: 4.6 → "0:04".
        public static string Clock(double sec) { var t = TimeSpan.FromSeconds(Math.Max(0, sec)); return $"{(int)t.TotalMinutes}:{t.Seconds:00}"; }

        /// 97 → "1 min 37 s".
        public static string Duration(double sec)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, sec));
            return t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min {t.Seconds} s" : $"{t.Seconds} s";
        }

        /// A run id (yyyyMMdd-HHmmss_suite_version) → "5 Oct 14:30".
        public static string When(string runId)
        {
            if (runId != null && runId.Length >= 15 && DateTime.TryParseExact(runId.Substring(0, 15), "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                return d.ToString("d MMM HH:mm", CultureInfo.InvariantCulture);
            return runId ?? "";
        }

        /// The kind of a report from its suite: "Live Check", "Level test", "Tool self-test".
        public static string ReportKind(string suite)
        {
            switch ((suite ?? "").ToUpperInvariant())
            {
                case "VAL": return "Live Check";
                case "LVL": return "Every level";
                case "SELF": return "Tool self-test";
                case "CONTRACT": return "Game hooks";
                case "TRK": return "Tracking events";
                case "FLOW": return "Flow test";
                case "REG": return "Saved progress";
                case "IAP": return "Purchase test";
                default: return suite;
            }
        }

        public static string Plural(int n, string one, string many = null) => n == 1 ? $"1 {one}" : $"{n} {many ?? one + "s"}";

        /// A count of a plural label: "1 test switched off", "2 places to buy", "4 feature unlocks" (step 4b-a: Plural with
        /// Singular made "1 tests switched off" and "2 places to buys"). The first word ending in s (not ss) is the noun.
        public static string CountOf(int n, string pluralLabel)
        {
            var many = (pluralLabel ?? "").ToLowerInvariant();
            if (n != 1) return $"{n} {many}";
            var words = many.Split(' ');
            var i = Array.FindIndex(words, w => w.EndsWith("s") && !w.EndsWith("ss"));
            if (i >= 0) words[i] = words[i].EndsWith("ies") ? words[i].Substring(0, words[i].Length - 3) + "y" : words[i].EndsWith("ses") ? words[i].Substring(0, words[i].Length - 1) : words[i].Substring(0, words[i].Length - 1);
            return "1 " + string.Join(" ", words);
        }

        /// "Events" → "event", "Feature unlocks" → "feature unlock", "Special cases" → "special case".
        public static string Singular(string label)
        {
            var s = (label ?? "").ToLowerInvariant();
            return s.EndsWith("ies") ? s.Substring(0, s.Length - 3) + "y" : s.EndsWith("ses") ? s.Substring(0, s.Length - 1) : s.TrimEnd('s');
        }

        static readonly System.Text.RegularExpressions.Regex s_code = new System.Text.RegularExpressions.Regex(@"\s*\([^()]*(->|\.cs|[A-Z][a-z]+[A-Z]\w*\.[A-Z]\w+)[^()]*\)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// A reason without its code hints, e.g. "… for the whole level (GameplayUIManager.ShowUI -> …)" → "… for the whole level".
        public static string NoCode(string text) => string.IsNullOrEmpty(text) ? text : s_code.Replace(text, "").Trim();

        /// A test case's readable name: its title, else the title the current expected results give its id, else the id.
        public static string CaseName(string id, string title)
        {
            if (!string.IsNullOrEmpty(title)) return title;
            if (string.IsNullOrEmpty(id)) return "Free play";
            var sc = QASpecs.Tracking?.scenarios?.Find(s => s.id == id);
            return sc != null && !string.IsNullOrEmpty(sc.title) ? sc.title : id;
        }
    }
}
