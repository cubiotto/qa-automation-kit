using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using QA.Automation.Suites.Flow;
using QA.Automation.Suites.Tracking;
using UnityEngine;

namespace QA.Automation.Suites.Resume
{
    // WP-AUTO step 3e (D-074, SIGNATURE_INDEX section 16): a level left mid-way comes back as it was, as a test template.
    // Written once in Core: no game type, only ILevelPlay (leave, play part of a level, what it shows), the game's start
    // state and the event probe. "What was on screen comes back" is a rule of the template (as level + 1 in 3d, D-071):
    // the picture is read before leaving and compared after; nothing expected is read from the game's settings.
    // WP-AUTO step 4b-c (SIGNATURE_INDEX section 20): the testers' Saved progress cases (sheet tab Saved_progress_cases)
    // run through the same template: how much is played, how the level is left, and what must come back (empty = as before).

    public static class ResumeRun
    {
        public const string Module = "reg";
        /// The rule (frozen here, never read from the game): KB section 6, "the saved board is resumed".
        public const string Rule = "a level left mid-way comes back as it was: the same level, hearts and board, and no new game_start";
        public const string StartEvent = "game_start";
        public static float OpenSec => QARunSettings.LevelOpenSec;   // Test settings (D-076), 15 s by default
        public const float SettleSec = 1.5f, BootSec = 40f;
        const string BeforeKey = "resume.before", LeftKey = "resume.leftUtc";

        public static string HowWords(string how) => how == "relaunch" ? "after the game was closed and opened again" : how == "app" ? "after leaving the app and coming back" : "after Back to Home";

        /// A Saved progress case as a record: what it plays and what it expects (null = as just before leaving).
        public static ResumeRecord FromCase(ResumeCase c) => new ResumeRecord
        {
            how = c.leave == "close" ? "relaunch" : c.leave == "app" ? "app" : "home",
            caseId = c.id,
            moves = Moves(c.fossils, c.marks, c.hearts),
            expect = new ResumeExpect
            {
                level = c.levelAfter, hearts = c.heartsAfter, fossils = c.fossilsAfter,
                anyBoard = string.Equals(c.board, "any", StringComparison.OrdinalIgnoreCase),
                gameStartSent = string.Equals(c.gameStart, "sent", StringComparison.OrdinalIgnoreCase),
                source = c.row ?? "Saved_progress_cases",
            },
        };

        public static string Moves(int fossils, int marks, int hearts) =>
            $"{QAWords.Plural(fossils, "fossil")} found, {marks} X marked, {QAWords.Plural(hearts, "heart")} lost";

        /// The level a case plays: N (or empty) is the template's level, as in a Tracking test case.
        public static int LevelOf(ResumeCase c) =>
            int.TryParse(c?.level, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 1 ? n : TrackingPlay.PlayLevel;

        /// Cells that differ between two board pictures (each cell as it is drawn), -1 when one is missing.
        public static int CellsChanged(string a, string b)
        {
            if (a == null || b == null) return -1;
            var x = a.Split('|'); var y = b.Split('|');
            if (x.Length != y.Length) return Math.Max(x.Length, y.Length);
            return x.Where((c, i) => c != y[i]).Count();
        }

        static bool Planted(ResumeRecord r, string what) => r.planted && (r.plantedWhat ?? "hearts") == what;

        /// The values expected after coming back: the case's, else the same as before (planted controls: one more).
        public static int ExpectedLevel(ResumeRecord r) => r.expect?.level ?? r.before?.level ?? -1;
        public static int ExpectedHearts(ResumeRecord r) => (r.expect?.hearts ?? r.before?.hearts ?? -1) + (Planted(r, "hearts") ? 1 : 0);
        public static int ExpectedFossils(ResumeRecord r) => (r.expect?.fossils ?? r.before?.found ?? -1) + (Planted(r, "fossils") ? 1 : 0);

        /// Where an expected value comes from: the case's row when it gave one, else the template's rule.
        static string From(ResumeRecord r, int? given, string what) =>
            (given.HasValue ? $"your Saved progress case {r.caseId} ({r.expect?.source})" : Rule) + (Planted(r, what) ? $" (PLANTED: one {(what == "hearts" ? "heart" : "fossil")} more)" : "");

        /// The problems, in the order they matter (RULES R7.8 parts). Empty = the level came back as expected.
        public static List<(string what, string expected, string actual, string source)> Problems(ResumeRecord r)
        {
            var list = new List<(string, string, string, string)>();
            var when = HowWords(r.how);
            var e = r.expect;
            switch (r.stopped)
            {
                case "start": list.Add(("the level to play", "the start state set on Home", "the game did not move to that level", "ILevelPlay.StartFixture")); return list;
                case "open": list.Add(("the level opens and takes input", $"the level open within {OpenSec:0} s", "it did not open", "the game map's play button (roles.play)")); return list;
                case "case": list.Add(("this case can't be played", r.moves ?? "the moves the case asks for", r.why ?? "the level allows less", $"your Saved progress case {r.caseId} ({e?.source}): change the row")); return list;
                case "part": list.Add(("part of the level played", r.moves ?? "progress made without winning", "the game did not take the moves" + (r.why != null ? ": " + r.why : ""), "ILevelPlay.PlayMoves")); return list;
                case "leave": list.Add(("leaving the level", r.how == "relaunch" ? "the game closed and opened again" : r.how == "app" ? "the app left and come back to" : "Home on screen", "it did not happen", r.how == "home" ? "the gameplay screen's back button (game map)" : "D-074 (the PC or a person leaves or closes the game)")); return list;
                case "back": list.Add(($"the level {when}", r.how == "app" ? $"the level on screen and taking input within {OpenSec:0} s" : $"the level open within {OpenSec:0} s after Play", "it did not open", "the game map's play button (roles.play)")); return list;
            }
            if (r.before == null || r.after == null) { list.Add(($"the level {when}", "read before and after", "not read", Rule)); return list; }
            if (r.after.level != ExpectedLevel(r)) list.Add(($"the level {when}", $"level {ExpectedLevel(r)}", $"level {r.after.level}", From(r, e?.level, "level")));
            if (r.after.hearts != ExpectedHearts(r)) list.Add(($"the hearts {when}", QAWords.Plural(ExpectedHearts(r), "heart"), QAWords.Plural(r.after.hearts, "heart"), From(r, e?.hearts, "hearts")));
            if ((e?.fossils != null || Planted(r, "fossils") || r.before.found >= 0) && r.after.found != ExpectedFossils(r))
                list.Add(($"the fossils found {when}", QAWords.Plural(ExpectedFossils(r), "fossil"), r.after.found < 0 ? "not read" : QAWords.Plural(r.after.found, "fossil"), From(r, e?.fossils, "fossils")));
            var changed = CellsChanged(r.before.board, r.after.board);
            if (e?.anyBoard != true && changed != 0) list.Add(($"the board {when}", $"every cell as before ({r.before.progress})", changed < 0 ? "the board was not on screen" : $"{changed} cell(s) changed ({r.after.progress})", Rule));
            if (e?.gameStartSent == true)
            {
                if (r.gameStarts == 0) list.Add(($"{StartEvent} {when}", $"{StartEvent} sent (your case says the level starts again)", "none sent", From(r, 0, "gameStart")));
            }
            else if (r.gameStarts > 0) list.Add(($"{StartEvent} {when}", $"no {StartEvent} (a resumed level is not a new game)", $"{r.gameStarts} sent", "KB section 6 resume rule (GameManager.Logic.cs:40-83)"));
            return list;
        }

        /// In plain words: "came back as it was after Back to Home: level 1, 1 heart, 1 of 4 fossils found; no game_start".
        public static string Says(ResumeRecord r)
        {
            if (r == null) return "";
            var p = Problems(r);
            if (p.Count == 0)
            {
                var asBefore = r.expect == null || (r.expect.level == null && r.expect.hearts == null && r.expect.fossils == null && !r.expect.anyBoard && !r.expect.gameStartSent);
                return $"came back {(asBefore ? "as it was" : "as your case expects")} {HowWords(r.how)}: {r.after}; {(r.expect?.gameStartSent == true ? StartEvent + " sent" : "no " + StartEvent)}" +
                       (r.moves != null && r.caseId != null ? $" (played before leaving: {r.moves})" : "") + (r.away > 0 ? $" ({r.away.ToString("0", CultureInfo.InvariantCulture)} s away)" : "");
            }
            var (what, expected, actual, _) = p[0];
            return $"{char.ToUpperInvariant(what[0]) + what.Substring(1)}: expected {expected}, but {actual}" + (p.Count > 1 ? $" (and {p.Count - 1} more problem{(p.Count > 2 ? "s" : "")})" : "");
        }

        public static void Decide(QAContext ctx, ResumeRecord r)
        {
            var p = Problems(r);
            if (p.Count > 0)
                throw new QAAssertionException(p[0].what + (p.Count > 1 ? $" (and {p.Count - 1} more problem{(p.Count > 2 ? "s" : "")})" : ""), p[0].expected, p[0].actual, p[0].source);
            ctx.Assert.True(true, Says(r), r.caseId != null ? $"your Saved progress case {r.caseId} ({r.expect?.source}); {Rule}" : Rule);
        }

        // ------------------------------------------------------------------ on the device

        /// Before leaving: the game's own start state, the level opened, part of it played, the picture read.
        public static IEnumerator Before(QAContext ctx, ILevelPlay play, ResumeRecord r, int level = TrackingPlay.PlayLevel, int fossils = 1, int marks = 1, int hearts = 1)
        {
            Exception error = null;
            r.moves = r.moves ?? Moves(fossils, marks, hearts);
            yield return Try(TrackingPlay.SetUp(ctx, play, "level_N_first_play", level), e => error = e);   // save captured, ads off
            if (error != null) { r.stopped = "start"; QALog.Warn(Module, $"{ctx.TestId}: {error.Message}"); yield break; }
            ctx.Step($"open level {level}");
            yield return Try(Open(ctx, play), e => error = e);
            if (error != null) { r.stopped = "open"; Shot(ctx, r, "did_not_open", error); yield break; }
            ctx.Step($"play part of the level ({r.moves})");
            yield return Try(play.PlayMoves(ctx, fossils, marks, hearts), e => error = e);
            if (error is QACaseException) { r.stopped = "case"; r.why = error.Message; QALog.Warn(Module, $"{ctx.TestId}: this case can't be played: {error.Message}"); yield break; }
            if (error != null) { r.stopped = "part"; r.why = error.Message; Shot(ctx, r, "part_not_played", error); yield break; }
            r.before = play.Picture();
            QALog.Info(Module, $"{ctx.TestId}: before leaving: {r.before}");
        }

        /// Back to Home, a moment on Home (the case's Away seconds, else 1 s), then Play again.
        public static IEnumerator ViaHome(QAContext ctx, ILevelPlay play, ResumeRecord r, float awaySec = 1f)
        {
            if (play.LeaveAction == null) throw new QASkipException("this game's map has no way back from the gameplay screen (its back button)");
            Exception error = null;
            ctx.Step("go back to Home from the level");
            var t0 = DateTime.UtcNow;
            yield return Try(Leave(ctx, play), e => error = e);
            if (error != null) { r.stopped = "leave"; Shot(ctx, r, "did_not_leave", error); yield break; }
            yield return QAWait.Seconds(Math.Max(1f, awaySec));
            r.away = Math.Round((DateTime.UtcNow - t0).TotalSeconds, 1);
            yield return After(ctx, play, r, null);
        }

        /// WP-AUTO step 4b-c: the app left for real (the phone's Home key) and come back to, by the PC or a person (D-074);
        /// the level is still on screen, so nothing is tapped to come back.
        public static IEnumerator ViaApp(QAContext ctx, ILevelPlay play, ResumeRecord r, float awaySec = -1f)
        {
            Exception error = null;
            var mark = QAProbes.Events.Mark();
            LeaveResult left = null;
            yield return Try(QAOutside.LeaveAndComeBack(ctx, x => left = x, awaySec), e => error = e);
            if (error != null) { r.stopped = "leave"; Shot(ctx, r, "did_not_leave", error); yield break; }
            r.away = Math.Round(left?.awaySec ?? 0, 1);
            yield return After(ctx, play, r, mark);
        }

        /// Phase 1 of the relaunch: the picture kept in the journal, then the PC or a person closes the game (the process
        /// ends here). Phase 2 runs after the relaunch (ctx.ResumedFromKill).
        public static IEnumerator Close(QAContext ctx, ResumeRecord r, float closedSec = 0f)
        {
            ctx.SaveState(BeforeKey, JsonConvert.SerializeObject(r.before));
            ctx.SaveState(LeftKey, DateTime.UtcNow.ToString("o"));
            yield return QAOutside.CloseAndReopen(ctx, closedSec);
            r.stopped = "leave";                                       // only reached when the game was not closed
        }

        /// Phase 2 of the relaunch: the game booted again; ads off again (on at every start, D-069), Play, compare.
        public static IEnumerator AfterRelaunch(QAContext ctx, ILevelPlay play, ResumeRecord r)
        {
            QAOutside.AfterRelaunch(ctx);
            var before = ctx.LoadState(BeforeKey);
            if (before == null) throw new InvalidOperationException("the picture from before the relaunch is not in the journal");
            r.before = JsonConvert.DeserializeObject<LevelPicture>(before);
            if (DateTime.TryParse(ctx.LoadState(LeftKey), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var left)) r.away = Math.Round((DateTime.UtcNow - left).TotalSeconds, 1);
            yield return ctx.WaitScreen(play.HomeScreen, BootSec);
            yield return FlowUnlock.AdsOff(ctx, play);
            yield return After(ctx, play, r, null);
        }

        /// Play again (or, after leaving the app, the level still on screen), the level takes input, the picture read again,
        /// game_start counted, then the level is won.
        static IEnumerator After(QAContext ctx, ILevelPlay play, ResumeRecord r, int? markFrom)
        {
            Exception error = null;
            var mark = markFrom ?? QAProbes.Events.Mark();
            if (markFrom == null)
            {
                ctx.Step("play again: the saved level should come back");
                yield return Try(Open(ctx, play), e => error = e);
            }
            else
            {
                ctx.Step("back in the game: the level should still be on screen");
                yield return Try(OnScreen(ctx, play), e => error = e);
            }
            if (error != null) { r.stopped = "back"; Shot(ctx, r, "did_not_come_back", error); yield break; }
            yield return QAWait.Seconds(SettleSec);
            r.after = play.Picture();
            r.gameStarts = QAProbes.Events.Since(mark).Count(e => e.Name == StartEvent && !e.Params.ContainsKey(QAValidator.PlantedParam));
            QALog.Info(Module, $"{ctx.TestId}: after coming back: {r.after}; {r.gameStarts} {StartEvent}");
            if (!r.planted && Problems(r).Count > 0) ctx.Screenshot("not_as_expected");   // the screen is the evidence
            ctx.Step("win the level from where it was left");
            yield return Try(Win(ctx, play), e => error = e);
            if (error != null) QALog.Warn(Module, $"{ctx.TestId}: the level could not be won after coming back: {error.Message}");
        }

        static IEnumerator Open(QAContext ctx, ILevelPlay play)
        {
            yield return ctx.Do(play.PlayAction);
            yield return OnScreen(ctx, play);
        }

        static IEnumerator OnScreen(QAContext ctx, ILevelPlay play)
        {
            yield return ctx.WaitScreen(play.GameplayScreen, OpenSec);
            yield return ctx.WaitUntil("the level takes input", () => play.LevelReady, OpenSec);
        }

        static IEnumerator Leave(QAContext ctx, ILevelPlay play)
        {
            yield return ctx.Do(play.LeaveAction);
            yield return ctx.WaitScreen(play.HomeScreen, OpenSec);
        }

        static IEnumerator Win(QAContext ctx, ILevelPlay play)
        {
            yield return play.WinLevel(ctx);
            yield return ctx.WaitScreen(play.WinScreen, 15f);
            yield return ctx.Do(play.WinExitAction);
        }

        static void Shot(QAContext ctx, ResumeRecord r, string what, Exception e)
        {
            QALog.Warn(Module, $"{ctx.TestId}: stopped at '{r.stopped}': {e.Message}");
            if (!r.planted) ctx.Screenshot(what);
        }

        static IEnumerator Try(IEnumerator body, Action<Exception> failed)
        {
            var inner = new QAScheduler(body);
            while (inner.Tick()) yield return null;
            if (inner.Error == null) yield break;
            var e = inner.Error;
            while (e is QANestedException && e.InnerException != null) e = e.InnerException;
            if (e is QASkipException) throw e;
            failed(e);
        }

        public static void Record(QAContext ctx, ResumeRecord r) { ctx.Record.resume = r; }
        public static ILevelPlay Play() => QAGame.Play ?? throw new QASkipException("this game's adapter gives no level play (ILevelPlay)");

        /// The testers' cases (level_spec resumeCases), in the sheet's order.
        public static List<ResumeCase> Cases() => QASpecs.Levels?.resumeCases ?? new List<ResumeCase>();

        /// One case from start to verdict, also after the relaunch of a "close" case.
        public static IEnumerator RunCase(QAContext ctx, ResumeCase c, ResumeRecord r)
        {
            var play = Play();
            var away = c.awaySec.HasValue ? (float)c.awaySec.Value : -1f;
            try
            {
                if (r.how == "relaunch" && ctx.ResumedFromKill) { yield return AfterRelaunch(ctx, play, r); }
                else
                {
                    // leaving the app and closing the game are done for real, by the PC (QA Tool) or a person (D-074)
                    if (r.how != "home" && QAOutside.Who(ctx) == Helper.None) throw new QASkipException(QAOutside.NobodyWhy(r.how == "app" ? "Leaving the app" : "Closing the game"));
                    yield return Before(ctx, play, r, LevelOf(c), c.fossils, c.marks, c.hearts);
                    if (r.stopped == null)
                    {
                        if (r.how == "home") yield return ViaHome(ctx, play, r, away > 0 ? away : 1f);
                        else if (r.how == "app") yield return ViaApp(ctx, play, r, away);
                        else yield return Close(ctx, r, away > 0 ? away : 0f);
                    }
                }
            }
            finally { Record(ctx, r); }
        }
    }

    [QATest("REG-RESUME-001", "After Back to Home, the level comes back as it was", TimeoutSec = 150f, FailurePicture = false)]
    public sealed class ResumeAfterHome : QATestCase
    {
        public override IEnumerator Setup(QAContext ctx) { yield break; }   // the start state is the template's own

        public override IEnumerator Run(QAContext ctx)
        {
            var play = ResumeRun.Play();
            var r = new ResumeRecord { how = "home" };
            try
            {
                yield return ResumeRun.Before(ctx, play, r);
                if (r.stopped == null) yield return ResumeRun.ViaHome(ctx, play, r);
            }
            finally { ResumeRun.Record(ctx, r); }
            ResumeRun.Decide(ctx, r);
        }
    }

    /// The PC (QA Tool, T3) or a person (Assisted mode, T2) closes the game and opens it again (D-074); the test continues
    /// after the relaunch.
    [QATest("REG-RESUME-002", "After the game is closed and opened again, the level comes back as it was", Tier = Tier.T3, PersonCanHelp = true, Relaunches = true, TimeoutSec = 240f, FailurePicture = false)]
    public sealed class ResumeAfterRelaunch : QATestCase
    {
        public override IEnumerator Setup(QAContext ctx) { yield break; }

        public override IEnumerator Run(QAContext ctx)
        {
            var play = ResumeRun.Play();
            var r = new ResumeRecord { how = "relaunch" };
            try
            {
                if (!ctx.ResumedFromKill)
                {
                    if (QAOutside.Who(ctx) == Helper.None) throw new QASkipException(QAOutside.NobodyWhy("Closing the game"));
                    yield return ResumeRun.Before(ctx, play, r);
                    if (r.stopped == null) yield return ResumeRun.Close(ctx, r);
                }
                else yield return ResumeRun.AfterRelaunch(ctx, play, r);
            }
            finally { ResumeRun.Record(ctx, r); }
            ResumeRun.Decide(ctx, r);
        }
    }

    [QATest("REG-RESUME-901", "Self-check: a wrong number of hearts after coming back, planted on purpose, is caught", TimeoutSec = 150f, ExpectedResult = "FAIL", FailurePicture = false)]
    public sealed class ResumeControl : QATestCase
    {
        public override IEnumerator Setup(QAContext ctx) { yield break; }

        public override IEnumerator Run(QAContext ctx)
        {
            var play = ResumeRun.Play();
            var r = new ResumeRecord { how = "home", planted = true, plantedWhat = "hearts" };
            ctx.Step("planted: after Back to Home, one heart more than before is expected");
            try
            {
                yield return ResumeRun.Before(ctx, play, r);
                if (r.stopped == null) yield return ResumeRun.ViaHome(ctx, play, r);
            }
            finally { ResumeRun.Record(ctx, r); }
            // caught only for the planted reason: a level that never came back proves nothing (SKIPPED, the control misses)
            if (r.after == null) throw new QASkipException($"the level did not come back ({r.stopped}), so the planted hearts could not be judged");
            ResumeRun.Decide(ctx, r);
        }
    }

    /// WP-AUTO step 4b-c: one automatic test per Saved_progress_cases row (REG-RC-<case>). Back to Home runs alone (T1);
    /// leaving the app and closing the game need the PC (QA Tool, T3) or a person (Assisted mode, T2), else Skipped.
    [QATest("REG-RC", "Saved progress cases, from your sheet", PersonCanHelp = true, Relaunches = true, TimeoutSec = 240f, FailurePicture = false)]
    public sealed class ResumeCaseTest : QATestCase, IDataDrivenTest
    {
        public IEnumerable<TestCaseInstance> Expand(QAContext ctx)
        {
            var cases = ResumeRun.Cases();
            if (cases.Count == 0) { yield return new TestCaseInstance { Id = "REG-RC-000", Title = "Saved progress cases: none in your expected results (tab Saved_progress_cases)", Data = null }; yield break; }
            foreach (var c in cases) yield return new TestCaseInstance { Id = "REG-RC-" + c.id, Title = "Saved progress case: " + (string.IsNullOrEmpty(c.title) ? c.id : c.title), Data = c.id };
        }

        public override IEnumerator Setup(QAContext ctx) { yield break; }

        public override IEnumerator Run(QAContext ctx)
        {
            var id = ctx.Data as string ?? throw new QASkipException("no Saved progress cases in your expected results (tab Saved_progress_cases)");
            var c = ResumeRun.Cases().FirstOrDefault(x => x.id == id) ?? throw new QASkipException($"the case {id} is no longer in your expected results");
            var r = ResumeRun.FromCase(c);
            yield return ResumeRun.RunCase(ctx, c, r);
            ResumeRun.Decide(ctx, r);
        }
    }

    [QATest("REG-RC-901", "Self-check: a Saved progress case with a wrong number of fossils, planted on purpose, is caught", TimeoutSec = 150f, ExpectedResult = "FAIL", FailurePicture = false)]
    public sealed class ResumeCaseControl : QATestCase
    {
        public override IEnumerator Setup(QAContext ctx) { yield break; }

        public override IEnumerator Run(QAContext ctx)
        {
            // the first Back to Home case (it runs alone), else a built-in one with the template's moves; the case's own values
            // stay, one fossil more is planted on top
            var c = ResumeRun.Cases().FirstOrDefault(x => x.leave == "home")
                    ?? new ResumeCase { id = "built-in", title = "built-in Back to Home case", level = "N", fossils = 1, marks = 1, hearts = 1, leave = "home", board = "as before", gameStart = "not sent", row = "the control's own case" };
            var r = ResumeRun.FromCase(c);
            r.planted = true; r.plantedWhat = "fossils";
            ctx.Step($"planted: case {c.id}, after Back to Home one fossil more than expected");
            yield return ResumeRun.RunCase(ctx, c, r);
            if (r.after == null) throw new QASkipException($"the level did not come back ({r.stopped}), so the planted fossils could not be judged");
            ResumeRun.Decide(ctx, r);
        }
    }
}
