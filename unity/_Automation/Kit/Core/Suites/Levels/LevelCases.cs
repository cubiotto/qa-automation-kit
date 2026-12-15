using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using QA.Automation.Suites.Flow;
using UnityEngine;

namespace QA.Automation.Suites.Levels
{
    // WP-AUTO step 4b-c (SIGNATURE_INDEX section 20): the testers' Level cases (sheet tab Level_cases), as a test template.
    // A case names a level and the facts it must show, each at its moment: opened, won, home after win, reward claimed.
    // The words come from the game map's levelFacts (ILevelPlay.Facts); every expected value is the tester's (D-037).

    public static class LevelCaseRun
    {
        public const string Module = "lvl";
        public static readonly string[] Moments = { "opened", "won", "home after win", "reward claimed" };
        public static float OpenSec => QARunSettings.LevelOpenSec;
        public static float PopupSec => QARunSettings.WinPopupSec;
        /// A popup expected "not shown" is watched this long before it counts as not shown.
        public const float NotShownSec = 3f, SettleSec = 1f;

        public static List<LevelCase> Cases() => QASpecs.Levels?.levelCases ?? new List<LevelCase>();
        public static string Id(LevelCase c) => "LVL-TC-" + c.id;
        public static int MomentIndex(string when) => Array.IndexOf(Moments, (when ?? "").Trim().ToLowerInvariant());

        static bool Relative(string expected, out int by)
        {
            by = 0;
            var e = (expected ?? "").Trim();
            return e.Length > 1 && (e[0] == '+' || e[0] == '-') && int.TryParse(e, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out by);
        }

        /// The rule a check is judged by: "+1" is one more than at the start (on Home, before the level opened); null when
        /// that start value was not read.
        public static string Resolve(string expected, int? before)
        {
            if (!Relative(expected, out var by)) return (expected ?? "").Trim();
            return before.HasValue ? "=" + (before.Value + by).ToString(CultureInfo.InvariantCulture) : null;
        }

        /// One fact judged: its record row filled (expected in words, what was seen, the verdict).
        public static LevelCaseCheckRecord Judge(LevelCaseCheck c, LevelFact fact, int? value, bool shown, int? before, bool planted = false)
        {
            var rec = new LevelCaseCheckRecord { when = c.when, check = c.check, expected = c.expected, row = c.row, planted = planted };
            var exp = (c.expected ?? "").Trim();
            if (fact == null) { rec.expectedWords = exp; rec.actual = $"this game can't check \"{c.check}\" (not in its game map's levelFacts)"; rec.verdict = "FAIL"; return rec; }
            if (fact.IsPopup)
            {
                var want = exp == "shows";
                rec.expectedWords = want ? $"the {c.check} shows" : $"no {c.check}";
                rec.actual = shown ? $"the {c.check} showed" : $"no {c.check} came";
                rec.verdict = shown == want && (exp == "shows" || exp == "not shown") ? "PASS" : "FAIL";
                return rec;
            }
            var rule = Resolve(exp, before);
            rec.expectedWords = rule == null ? exp : RuleWords(exp, rule, before);
            if (rule == null) { rec.actual = $"its value before the level was not read, so {exp} can't be judged"; rec.verdict = "FAIL"; return rec; }
            if (!value.HasValue) { rec.actual = "not read"; rec.verdict = "FAIL"; return rec; }
            var res = RuleEvaluator.Evaluate(rule, true, value.Value, null);
            rec.actual = value.Value.ToString(CultureInfo.InvariantCulture);
            rec.verdict = res.Verdict == RuleVerdict.Pass ? "PASS" : "FAIL";
            return rec;
        }

        static string RuleWords(string exp, string rule, int? before)
        {
            if (Relative(exp, out _)) return $"{rule.Substring(1)} ({exp} on the {before} before the level)";
            var k = RuleKinds.Expect(rule);
            return string.IsNullOrEmpty(k) ? rule : k;
        }

        /// The problems, in the order they matter (RULES R7.8 parts). Empty = every fact as the case expects.
        public static List<(string what, string expected, string actual, string source)> Problems(LevelCaseRecord r)
        {
            var list = new List<(string, string, string, string)>();
            var src = $"your Level case {r.id}";
            // a fact that failed says more than the stop it caused (no reward to claim after "chapter reward: not shown")
            foreach (var k in r.checks.Where(k => k.verdict == "FAIL"))
                list.Add(($"level {r.level}, {k.when}: {k.check}", k.expectedWords, k.actual, $"{src} ({k.row})" + (k.planted ? " (PLANTED)" : "")));
            switch (r.stopped)
            {
                case "start": list.Add(($"the game set to level {r.level}", $"level {r.level} next on Home", r.why ?? "the game did not move to that level", "ILevelPlay.StartFixture")); break;
                case "open": list.Add(($"level {r.level} opens and takes input", $"the level open within {OpenSec:0} s", "it did not open", src)); break;
                case "missing": list.Add(($"level {r.level}", $"a level {r.level} that opens (your case checks it after it opened)", $"the game has no level {r.level}", src)); break;
                case "win": list.Add(($"level {r.level} won", "the game's own way to win", r.why ?? "the level could not be won", "ILevelPlay.WinLevel")); break;
                case "popup": list.Add(($"the win popup after level {r.level}", $"the win popup within {PopupSec:0} s", "it did not come", "the game map's win popup (roles.win)")); break;
                case "home": list.Add(("Home after the win", "Home on screen after the win popup", "it did not come", "the game map's win popup exit (roles.winExit)")); break;
                case "reward": list.Add(("a reward to claim", "a reward popup on Home to claim", "none came", src)); break;
            }
            return list;
        }

        public static string Says(LevelCaseRecord r)
        {
            if (r == null) return "";
            var p = Problems(r);
            if (p.Count == 0)
            {
                var judged = r.checks.Where(k => k.verdict == "PASS").ToList();
                return $"level {r.level}: {QAWords.CountOf(judged.Count, "facts")} as expected: " + string.Join("; ", judged.Select(k => $"{k.when}, {k.check} {k.actual.Replace($"the {k.check} ", "")}"));
            }
            var (what, expected, actual, _) = p[0];
            return $"{char.ToUpperInvariant(what[0]) + what.Substring(1)}: expected {expected}, but {actual}" + (p.Count > 1 ? $" (and {p.Count - 1} more problem{(p.Count > 2 ? "s" : "")})" : "");
        }

        public static string Says(LevelCaseRecord r, string result, string failure) =>
            r == null || (result != "PASS" && Problems(r).Count == 0 && !string.IsNullOrEmpty(failure)) ? failure ?? "" : Says(r);

        public static void Decide(QAContext ctx, LevelCaseRecord r)
        {
            var p = Problems(r);
            if (p.Count > 0)
                throw new QAAssertionException(p[0].what + (p.Count > 1 ? $" (and {p.Count - 1} more problem{(p.Count > 2 ? "s" : "")})" : ""), p[0].expected, p[0].actual, p[0].source);
            ctx.Assert.True(true, Says(r), $"your Level case {r.id} ({r.row})");
        }

        /// The control's copy of a case: its first "opened" check (else its first check) planted wrong.
        public static (LevelCase copy, int planted) Plant(LevelCase c, Func<string, LevelFact> factOf)
        {
            var copy = new LevelCase { id = c.id, title = c.title, row = c.row, level = c.level, checks = c.checks.Select(k => new LevelCaseCheck { when = k.when, check = k.check, expected = k.expected, note = k.note, row = k.row }).ToList() };
            var i = copy.checks.FindIndex(k => MomentIndex(k.when) == 0);
            if (i < 0) i = 0;
            if (copy.checks.Count == 0) return (copy, -1);
            var k0 = copy.checks[i];
            var f = factOf(k0.check);
            k0.expected = f != null && f.IsPopup ? (k0.expected == "shows" ? "not shown" : "shows") : "=-1";
            return (copy, i);
        }

        // ------------------------------------------------------------------ on the device

        /// Plays one case: the start state, the "before" values on Home, then each moment the case needs, judging its facts
        /// when it comes. Fills the record; never throws for what the game did (that is the verdict's business).
        public static IEnumerator Play(QAContext ctx, ILevelPlay play, LevelCase c, LevelCaseRecord r, int plantedIndex = -1)
        {
            var facts = play.Facts ?? new List<LevelFact>();
            LevelFact FactOf(string word) => facts.FirstOrDefault(f => string.Equals(f.Word, (word ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
            var last = c.checks.Count == 0 ? 0 : c.checks.Max(k => Math.Max(0, MomentIndex(k.when)));

            QAStateGuard.CaptureIfNeeded();                                   // the run puts the save back (RULES R7.2)
            yield return FlowUnlock.AdsOff(ctx, play);
            var start = play.StartFixture(c.level, null);
            ctx.Step($"start state: level {c.level} next, tutorials done", start);
            foreach (var id in FixtureList.Split(start)) yield return ctx.Game.Fixtures.Apply(ctx, id);
            yield return ctx.WaitScreen(play.HomeScreen, 15f);
            if (play.Level != c.level) { r.stopped = "start"; r.why = $"Home is on level {play.Level}"; yield break; }
            // the values a "+1" is counted from, read on Home before the level opens
            var before = facts.Where(f => !f.IsPopup).ToDictionary(f => f.Word, f => Safe(f.Read));
            QALog.Info(Module, $"{ctx.TestId}: before level {c.level}: {string.Join(", ", before.Select(kv => $"{kv.Key} {kv.Value?.ToString() ?? "?"}"))}");

            Exception error = null;
            for (int m = 0; m <= last && r.stopped == null; m++)
            {
                var when = Moments[m];
                if (m == 0)
                {
                    ctx.Step($"open level {c.level}");
                    if (!play.LevelExists(c.level))
                    {
                        // past the game's last level: Play shows what a player gets (a notice); only "opened" popups can be judged
                        yield return ctx.Do(play.PlayAction);
                        yield return QAWait.Seconds(1f);
                        yield return JudgeMoment(ctx, c, r, when, FactOf, before, plantedIndex);
                        if (last > 0) r.stopped = "missing";
                        yield break;
                    }
                    yield return Try(ctx.Do(play.PlayAction), e => error = e);
                    if (error == null) yield return Try(ctx.WaitScreen(play.GameplayScreen, OpenSec), e => error = e);
                    if (error == null) yield return Try(ctx.WaitUntil("the level takes input", () => play.LevelReady, OpenSec), e => error = e);
                    if (error != null) { r.stopped = "open"; Shot(ctx, r, "did_not_open", error); yield break; }
                    yield return QAWait.Seconds(SettleSec);
                }
                else if (m == 1)
                {
                    ctx.Step($"win level {c.level} (the game's own way)");
                    yield return Try(play.WinLevel(ctx), e => error = e);
                    if (error != null) { r.stopped = "win"; r.why = error.Message; Shot(ctx, r, "could_not_win", error); yield break; }
                    yield return Try(ctx.WaitScreen(play.WinScreen, PopupSec), e => error = e);
                    if (error != null) { r.stopped = "popup"; Shot(ctx, r, "no_win_popup", error); yield break; }
                    var until = Time.realtimeSinceStartup + LevelRun.SavedSec;   // the next level is saved once it moves on
                    while (play.Level == c.level && Time.realtimeSinceStartup < until) yield return null;
                }
                else if (m == 2)
                {
                    ctx.Step("leave the win popup for Home");
                    yield return Try(ctx.Do(play.WinExitAction), e => error = e);
                    if (error == null) yield return Try(ctx.WaitUntil("Home, or a popup on it", () => QAScreens.Current() != play.WinScreen && QAScreens.Current() != play.GameplayScreen, 15f), e => error = e);
                    if (error != null) { r.stopped = "home"; Shot(ctx, r, "no_home", error); yield break; }
                    yield return QAWait.Seconds(SettleSec);
                }
                else
                {
                    ctx.Step("claim the reward on Home");
                    var claim = facts.Where(f => f.IsPopup && f.Claim != null).ToList();
                    LevelFact up = null;
                    var by = Time.realtimeSinceStartup + PopupSec;
                    while ((up = claim.FirstOrDefault(f => QAScreens.Current() == f.Screen)) == null && Time.realtimeSinceStartup < by) yield return null;
                    if (up == null) { r.stopped = "reward"; Shot(ctx, r, "no_reward", new InvalidOperationException("no reward popup to claim")); yield break; }
                    yield return Try(ctx.Do(up.Claim), e => error = e);
                    if (error == null) yield return Try(ctx.WaitUntil($"the {up.Word} closed", () => QAScreens.Current() != up.Screen, 10f), e => error = e);
                    if (error != null) { r.stopped = "reward"; Shot(ctx, r, "reward_not_claimed", error); yield break; }
                    yield return QAWait.Seconds(SettleSec);
                }
                yield return JudgeMoment(ctx, c, r, when, FactOf, before, plantedIndex);
            }
            // leave the game where the next test can set its own start state (Home)
            if (QAScreens.Current() == play.WinScreen) yield return Try(ctx.Do(play.WinExitAction), e => { });
            else if (QAScreens.Current() == play.GameplayScreen && play.LeaveAction != null) yield return Try(ctx.Do(play.LeaveAction), e => { });
        }

        /// The facts of one moment: a popup expected to show is waited for (the win popup time limit), one expected not to
        /// show is watched for a few seconds; numbers are read now.
        static IEnumerator JudgeMoment(QAContext ctx, LevelCase c, LevelCaseRecord r, string when, Func<string, LevelFact> factOf, Dictionary<string, int?> before, int plantedIndex)
        {
            for (int i = 0; i < c.checks.Count; i++)
            {
                var k = c.checks[i];
                if (MomentIndex(k.when) != MomentIndex(when)) continue;
                var f = factOf(k.check);
                bool shown = false; int? value = null;
                if (f != null && f.IsPopup)
                {
                    var want = (k.expected ?? "").Trim() == "shows";
                    var until = Time.realtimeSinceStartup + (want ? PopupSec : NotShownSec);
                    while (!(shown = QAScreens.Current() == f.Screen) && Time.realtimeSinceStartup < until) yield return null;
                }
                else if (f != null) value = Safe(f.Read);
                int? b = f != null && before.TryGetValue(f.Word, out var bv) ? bv : null;
                var rec = Judge(k, f, value, shown, b, i == plantedIndex);
                r.checks.Add(rec);
                QALog.Info(Module, $"{ctx.TestId}: {when}, {k.check}: expected {rec.expectedWords}; {rec.actual} -> {rec.verdict}{(rec.planted ? " (PLANTED)" : "")}");
            }
        }

        static int? Safe(Func<int?> read) { try { return read?.Invoke(); } catch (Exception) { return null; } }

        static void Shot(QAContext ctx, LevelCaseRecord r, string what, Exception e)
        {
            QALog.Warn(Module, $"{ctx.TestId}: stopped at '{r.stopped}': {e.Message}");
            if (!r.planted) ctx.Screenshot($"L{r.level}_{what}");
        }

        static IEnumerator Try(IEnumerator body, Action<Exception> failed)
        {
            var inner = new QAScheduler(body);
            while (inner.Tick()) yield return null;
            if (inner.Error == null) yield break;
            var e = inner.Error;
            while (e is QANestedException && e.InnerException != null) e = e.InnerException;
            failed(e);
        }

        /// The checks whose moment never came (the case stopped before it), recorded as not judged.
        public static void CloseRecord(LevelCase c, LevelCaseRecord r)
        {
            foreach (var k in c.checks.Where(k => !r.checks.Any(x => x.row == k.row && x.check == k.check && x.when == k.when)))
                r.checks.Add(new LevelCaseCheckRecord { when = k.when, check = k.check, expected = k.expected, row = k.row, expectedWords = k.expected, actual = "its moment never came", verdict = "NOT JUDGED" });
        }

        public static LevelCaseRecord NewRecord(LevelCase c, bool planted = false) => new LevelCaseRecord { id = c.id, title = c.title, row = c.row, level = c.level, planted = planted };
        public static void Record(QAContext ctx, LevelCaseRecord r) { ctx.Record.levelCase = r; }
    }

    /// One automatic test per Level_cases case (LVL-TC-<case>), run with Every level.
    [QATest("LVL-TC", "Level cases, from your sheet", TimeoutSec = 150f, FailurePicture = false)]
    public sealed class LevelCaseTest : QATestCase, IDataDrivenTest
    {
        public IEnumerable<TestCaseInstance> Expand(QAContext ctx)
        {
            var cases = LevelCaseRun.Cases();
            if (cases.Count == 0) { yield return new TestCaseInstance { Id = "LVL-TC-000", Title = "Level cases: none in your expected results (tab Level_cases)", Data = null }; yield break; }
            foreach (var c in cases) yield return new TestCaseInstance { Id = LevelCaseRun.Id(c), Title = "Level case: " + (string.IsNullOrEmpty(c.title) ? c.id : c.title), Data = c.id };
        }

        public override IEnumerator Setup(QAContext ctx) { yield break; }

        public override IEnumerator Run(QAContext ctx)
        {
            var id = ctx.Data as string ?? throw new QASkipException("no Level cases in your expected results (tab Level_cases)");
            var c = LevelCaseRun.Cases().FirstOrDefault(x => x.id == id) ?? throw new QASkipException($"the case {id} is no longer in your expected results");
            var play = Lvl.Play();
            var r = LevelCaseRun.NewRecord(c);
            try { yield return LevelCaseRun.Play(ctx, play, c, r); }
            finally { LevelCaseRun.CloseRecord(c, r); LevelCaseRun.Record(ctx, r); }
            LevelCaseRun.Decide(ctx, r);
        }
    }

    [QATest("LVL-TC-901", "Self-check: a Level case with a wrong expected value, planted on purpose, is caught", TimeoutSec = 150f, ExpectedResult = "FAIL", FailurePicture = false)]
    public sealed class LevelCaseControl : QATestCase
    {
        public override IEnumerator Setup(QAContext ctx) { yield break; }

        public override IEnumerator Run(QAContext ctx)
        {
            var first = LevelCaseRun.Cases().FirstOrDefault(c => c.checks.Count > 0) ?? throw new QASkipException("no Level case to plant a wrong value on");
            var play = Lvl.Play();
            var facts = play.Facts ?? new List<LevelFact>();
            var (c, i) = LevelCaseRun.Plant(first, w => facts.FirstOrDefault(f => string.Equals(f.Word, (w ?? "").Trim(), StringComparison.OrdinalIgnoreCase)));
            ctx.Step($"planted: case {c.id}, {c.checks[i].when}, {c.checks[i].check} expected {c.checks[i].expected} (your case says {first.checks[i].expected})");
            var r = LevelCaseRun.NewRecord(c, planted: true);
            try { yield return LevelCaseRun.Play(ctx, play, c, r, i); }
            finally { LevelCaseRun.CloseRecord(c, r); LevelCaseRun.Record(ctx, r); }
            // caught only for the planted reason: a planted fact never judged proves nothing (SKIPPED, the control misses)
            if (!r.checks.Any(k => k.planted && k.verdict == "FAIL")) throw new QASkipException($"the planted fact was not judged ({r.stopped ?? "its moment never came"})");
            LevelCaseRun.Decide(ctx, r);
        }
    }
}
