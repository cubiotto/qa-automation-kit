using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using QA.Automation.Suites.Flow;
using UnityEngine;

namespace QA.Automation.Suites.Levels
{
    // WP-AUTO step 3d (D-071, SIGNATURE_INDEX section 14.3): every level played to a win, as a test template. Written once in
    // Core: no game type, only ILevelPlay (the game map's roles, the start state, the win hook), the expected results
    // (level_spec, frozen, D-037) and the log probe. One test per level.

    public static class LevelRun
    {
        public const string Module = "lvl";
        public const string Source = "level_spec (Levels)";
        /// The rule every level-based game keeps after a win (D-071 (3)); frozen here, never read from the game.
        public const string Rule = "a won level moves the player on to the next level (level + 1)";
        // step 4b-a (D-076): the time limits come from Test settings (15 s by default)
        public static float OpenSec => QARunSettings.LevelOpenSec;
        public static float PopupSec => QARunSettings.WinPopupSec;
        public const float SavedSec = 5f;

        /// The levels to play: the expected results' range (level_spec), else 1..the game's own count (the game map),
        /// with where the list came from.
        public static (List<int> levels, string from) Levels(LevelSpec spec, int gameCount)
        {
            var (all, from) = AllLevels(spec, gameCount);
            // step 4b-a (D-076): Test settings can cut the list to the levels this run plays
            var cut = QARunSettings.CutLevels(all);
            if (cut.Count == all.Count) return (all, from);
            return (cut, cut.Count == 0 ? $"{from}; Test settings' levels {QARunSettings.LevelsFrom?.ToString() ?? "first"}–{QARunSettings.LevelsTo?.ToString() ?? "last"} leave none of them"
                                        : $"{from}; this run plays levels {cut.First()} to {cut.Last()} (Test settings)");
        }

        static (List<int> levels, string from) AllLevels(LevelSpec spec, int gameCount)
        {
            if (spec?.range != null && spec.range.first >= 1 && spec.range.last >= spec.range.first)
                return (Enumerable.Range(spec.range.first, spec.range.last - spec.range.first + 1).ToList(),
                    $"{Source}: levels {spec.range.first} to {spec.range.last}{(spec.range.row != null ? " · " + spec.range.row : "")}");
            if (gameCount >= 1)
                return (Enumerable.Range(1, gameCount).ToList(), $"the game map's level count ({gameCount}): no Levels in the expected results, check by hand");
            return (new List<int>(), "no Levels in the expected results and no level count in the game map");
        }

        public static int ExpectedAfter(int level) => level + 1;
        /// The board size the Levels list gives this level (Level_sizes), null when it lists none (step 4b-c).
        public static int? ExpectedSize(LevelSpec spec, int level) { var row = spec?.levels?.FirstOrDefault(l => l.id == level); return row != null && row.size > 0 ? row.size : (int?)null; }
        public static string Id(int level) => "LVL-PLAY-" + level.ToString("000", CultureInfo.InvariantCulture);
        public static string Title(int level) => $"Level {level} is played to a win";

        /// The problems of one level, in the order they matter (RULES R7.8 parts). Empty = the level passed.
        public static List<(string what, string expected, string actual, string source)> Problems(LevelPlayRecord r)
        {
            var list = new List<(string, string, string, string)>();
            var at = $"level {r.level}";
            if (r.stopped == "start") list.Add(($"the game set to {at}", $"level {r.level} next on Home", "the game did not move to that level", "ILevelPlay.StartFixture (the game's own start state)"));
            else if (r.stopped == "missing") list.Add(($"level {r.level} in your Levels list", $"a level {r.level} that opens", $"the game has no level {r.level} (Play shows a notice instead: see the screen)", Source));
            else if (!r.opened) list.Add(($"{at} opens and takes input", "the level open within " + OpenSec.ToString("0", CultureInfo.InvariantCulture) + " s", "it did not open", Source));
            else if (!r.winPopup) list.Add(($"the win popup after {at} is won", "the win popup within " + PopupSec.ToString("0", CultureInfo.InvariantCulture) + " s", r.stopped == "win" ? "the level could not be won" : "it did not come", "the game map's win popup (roles.win)"));
            else if (r.savedAfter != r.expectedAfter) list.Add(($"the saved level after {at} is won", $"level {r.expectedAfter}", r.savedAfter.HasValue ? $"level {r.savedAfter.Value}" : "nothing saved", Rule + (r.planted ? " (PLANTED: level + 2)" : "")));
            // step 4b-c: the board as Level_sizes says (the owner's OK 2026-10-20), judged once the level opened
            if (r.opened && r.expectedSize.HasValue && r.size != r.expectedSize) list.Add(($"the board of {at}", $"{r.expectedSize}×{r.expectedSize}", r.size.HasValue ? $"{r.size}×{r.size}" : "not read", $"{Source}: Level_sizes"));
            if (r.errors > 0) list.Add(($"no unexpected error while {at} is played", "no error", $"{r.errors} error{(r.errors > 1 ? "s" : "")}, the first: {r.firstError}", "RULES R8.3 (errors the allowlist does not explain)"));
            return list;
        }

        /// The level in plain words: "won in 6 s: the win popup came, level 8 is next, no errors".
        public static string Says(LevelPlayRecord r)
        {
            var p = Problems(r);
            if (p.Count == 0)
                return $"won in {Math.Round(r.seconds).ToString("0", CultureInfo.InvariantCulture)} s: {(r.size.HasValue ? $"a {r.size}×{r.size} board, " : "")}the win popup came, level {r.savedAfter} is next, no errors";
            var (what, expected, actual, _) = p[0];
            return $"{Cap(what)}: expected {expected}, but {actual}" + (p.Count > 1 ? $" (and {p.Count - 1} more problem{(p.Count > 2 ? "s" : "")})" : "");
        }

        /// The level's row in a report: its own words, or the test's failure when the level itself had no problem (e.g. an
        /// error logged after its row was read, or a skip).
        public static string Says(LevelPlayRecord r, string result, string failure) =>
            r == null || ((result != "PASS") && Problems(r).Count == 0 && !string.IsNullOrEmpty(failure)) ? failure ?? "" : Says(r);

        static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        /// The level's result: the first problem fails it (R7.8 form); a pass says what was checked.
        public static void Decide(QAContext ctx, LevelPlayRecord r)
        {
            var p = Problems(r);
            if (p.Count > 0)
                throw new QAAssertionException(p[0].what + (p.Count > 1 ? $" (and {p.Count - 1} more problem{(p.Count > 2 ? "s" : "")})" : ""), p[0].expected, p[0].actual, p[0].source);
            ctx.Assert.True(true, Says(r), $"{Source}; {Rule}");
        }

        /// A copy of the record's expectation planted wrong (control LVL-PLAY-901): the saved level expected 2 levels on.
        public static int PlantedAfter(int level) => level + 2;

        // ------------------------------------------------------------------ on the device

        /// Plays one level from the game's own start state to the win and fills the record; never throws for what the level
        /// did (that is the verdict's business), only for a broken run (no adapter).
        public static IEnumerator Play(QAContext ctx, ILevelPlay play, LevelPlayRecord r)
        {
            QAStateGuard.CaptureIfNeeded();                                   // the run puts the save back (RULES R7.2)
            yield return FlowUnlock.AdsOff(ctx, play);
            var start = play.StartFixture(r.level, null);
            ctx.Step($"start state: level {r.level} next, tutorials done", start);
            foreach (var id in FixtureList.Split(start))
            {
                ctx.Step("start state", id);
                yield return ctx.Game.Fixtures.Apply(ctx, id);
            }
            yield return ctx.WaitScreen(play.HomeScreen, 15f);
            if (play.Level != r.level) { r.stopped = "start"; QALog.Warn(Module, $"{ctx.TestId}: Home is on level {play.Level}, not {r.level}"); yield break; }
            if (!play.LevelExists(r.level))
            {
                // past the game's last level: tap Play anyway, so the picture shows what a player gets (no 15 s wait)
                r.stopped = "missing";
                ctx.Step($"open level {r.level}: the game has no level {r.level}");
                yield return ctx.Do(play.PlayAction);
                var shownBy = Time.realtimeSinceStartup + 3f;
                while (QAScreens.Current() == play.HomeScreen && Time.realtimeSinceStartup < shownBy) yield return null;
                yield return QAWait.Seconds(0.5f);
                Picture(ctx, r, "no_such_level", new InvalidOperationException($"the game has no level {r.level}; Play shows {QAScreens.Current()}"));
                yield break;
            }

            ctx.Step($"open level {r.level}");
            var t0 = Time.realtimeSinceStartup;
            Exception error = null;
            yield return Try(Open(ctx, play), e => error = e);
            if (error != null) { r.stopped = "open"; Picture(ctx, r, "did_not_open", error); yield break; }
            r.opened = true;
            var pic = play.Picture();                                          // step 4b-c: the board size on screen
            r.size = pic != null && pic.size > 0 ? pic.size : (int?)null;

            ctx.Step($"win level {r.level} (the game's own way)");
            yield return Try(play.WinLevel(ctx), e => error = e);
            if (error != null) { r.stopped = "win"; Picture(ctx, r, "could_not_win", error); yield break; }
            yield return Try(ctx.WaitScreen(play.WinScreen, PopupSec), e => error = e);
            r.seconds = Math.Round(Time.realtimeSinceStartup - t0, 1);
            if (error != null) { r.stopped = "popup"; Picture(ctx, r, "no_win_popup", error); yield break; }
            r.winPopup = true;

            // the game saves the next level when the level is won; read it once it has moved on (or the time is up)
            var until = Time.realtimeSinceStartup + SavedSec;
            while (play.Level == r.level && Time.realtimeSinceStartup < until) yield return null;
            var saved = play.Level;
            r.savedAfter = saved < 0 ? (int?)null : saved;
            CountErrors(ctx, r);
            QALog.Info(Module, $"{ctx.TestId}: level {r.level} won in {QALog.Num(r.seconds, "0.0")} s; saved level {r.savedAfter?.ToString() ?? "none"} (expected {r.expectedAfter}{(r.planted ? ", PLANTED" : "")}); {r.errors} unexpected error(s)");

            ctx.Step("leave the win popup");
            yield return ctx.Do(play.WinExitAction);
            yield return ctx.WaitUntil("the win popup closed", () => QAScreens.Current() != play.WinScreen, 10f);
        }

        static IEnumerator Open(QAContext ctx, ILevelPlay play)
        {
            yield return ctx.Do(play.PlayAction);
            yield return ctx.WaitScreen(play.GameplayScreen, OpenSec);
            yield return ctx.WaitUntil("the level takes input", () => play.LevelReady, OpenSec);
        }

        /// The unexpected errors logged since the test began (the runner fails the test for them too, RULES R8.3; here they
        /// are counted for the level's row).
        static void CountErrors(QAContext ctx, LevelPlayRecord r)
        {
            var errors = LogProbe.Between(ctx.Record.logFrom, LogProbe.Count).Where(l => l.IsError && Allowlist.Match(l.Message) == null).ToList();
            r.errors = errors.Count;
            r.firstError = errors.Count > 0 ? Trim(errors[0].FirstLine, 160) : null;
        }

        static string Trim(string s, int n) => s == null || s.Length <= n ? s : s.Substring(0, n) + "...";

        /// A picture only when the screen is the evidence (D-071 (4)): the level did not open, could not be won, no popup.
        static void Picture(QAContext ctx, LevelPlayRecord r, string what, Exception e)
        {
            QALog.Warn(Module, $"{ctx.TestId}: level {r.level} stopped at '{r.stopped}': {e.Message}");
            CountErrors(ctx, r);
            if (!r.planted) ctx.Screenshot($"L{r.level}_{what}");
        }

        /// Runs a step of the play and hands its error over instead of throwing it.
        static IEnumerator Try(IEnumerator body, Action<Exception> failed)
        {
            var inner = new QAScheduler(body);
            while (inner.Tick()) yield return null;
            if (inner.Error == null) yield break;
            var e = inner.Error;
            while (e is QANestedException && e.InnerException != null) e = e.InnerException;
            failed(e);
        }

        /// The record's row into the test's record (the report's Levels), also when the test stops early.
        public static void Record(QAContext ctx, LevelPlayRecord r) { ctx.Record.level = r; }
    }

    static class Lvl
    {
        public static ILevelPlay Play() => QAGame.Play ?? throw new QASkipException("this game's adapter gives no level play (ILevelPlay)");
    }

    /// One automatic test per level the expected results list (D-071 (2)): LVL-PLAY-001, LVL-PLAY-002, ...
    [QATest("LVL-PLAY", "Every level is played to a win", TimeoutSec = 120f, FailurePicture = false)]
    public sealed class LevelPlayTest : QATestCase, IDataDrivenTest
    {
        public IEnumerable<TestCaseInstance> Expand(QAContext ctx)
        {
            var (levels, from) = LevelRun.Levels(QASpecs.Levels, QAGame.Play?.LevelCount ?? 0);
            QALog.Info(LevelRun.Module, $"LVL-PLAY: {levels.Count} level(s), from {from}");
            if (levels.Count == 0) { yield return new TestCaseInstance { Id = "LVL-PLAY-000", Title = "Every level: " + from, Data = null }; yield break; }
            foreach (var n in levels) yield return new TestCaseInstance { Id = LevelRun.Id(n), Title = LevelRun.Title(n), Data = n };
        }

        public override IEnumerator Setup(QAContext ctx) { yield break; }   // each level has its own start state

        public override IEnumerator Run(QAContext ctx)
        {
            if (!(ctx.Data is int level)) throw new QASkipException(LevelRun.Levels(QASpecs.Levels, QAGame.Play?.LevelCount ?? 0).from);
            var play = Lvl.Play();
            var r = new LevelPlayRecord { level = level, expectedAfter = LevelRun.ExpectedAfter(level), expectedSize = LevelRun.ExpectedSize(QASpecs.Levels, level) };
            // step 4 (owner 2026-10-13): once the game ran out of levels in this run, the later ones are not played
            if (s_missing.run != null && s_missing.run == ctx.Run?.runId && level > s_missing.level)
            {
                LevelRun.Record(ctx, r);
                throw new QASkipException($"not played: the game has no level {s_missing.level}, so it ends before level {level}");
            }
            try { yield return LevelRun.Play(ctx, play, r); }
            finally { LevelRun.Record(ctx, r); }
            if (r.stopped == "missing") s_missing = (ctx.Run?.runId, level);
            LevelRun.Decide(ctx, r);
        }

        static (string run, int level) s_missing;
    }

    [QATest("LVL-PLAY-901", "Self-check: a wrong next level after a win, planted on purpose, is caught", TimeoutSec = 120f, ExpectedResult = "FAIL", FailurePicture = false)]
    public sealed class LevelPlayControl : QATestCase
    {
        public override IEnumerator Setup(QAContext ctx) { yield break; }

        public override IEnumerator Run(QAContext ctx)
        {
            var (levels, _) = LevelRun.Levels(QASpecs.Levels, QAGame.Play?.LevelCount ?? 0);
            if (levels.Count == 0) throw new QASkipException("no level to play for the control");
            var play = Lvl.Play();
            var level = levels[0];
            var r = new LevelPlayRecord { level = level, expectedAfter = LevelRun.PlantedAfter(level), planted = true };
            ctx.Step($"planted: after level {level} is won, level {r.expectedAfter} expected next (the rule says {LevelRun.ExpectedAfter(level)})");
            try { yield return LevelRun.Play(ctx, play, r); }
            finally { LevelRun.Record(ctx, r); }
            // caught only for the planted reason: a level that never reached the win proves nothing (SKIPPED, the control misses)
            if (!r.winPopup) throw new QASkipException($"level {level} did not reach the win popup ({r.stopped}), so the planted level could not be judged");
            LevelRun.Decide(ctx, r);
        }
    }
}
