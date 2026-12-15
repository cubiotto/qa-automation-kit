using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using QA.Automation.Suites.Resume;
using QA.Automation.Suites.Tracking;

namespace QA.Automation.SelfSuite
{
    // WP-AUTO step 3e self-tests (D-074, SIGNATURE_INDEX section 16): the saved-progress judging, the steps that leave a
    // level or the app, and known bugs in a tracking verdict, on inline data only (so they run in the Editor too).

    [QATest("SELF-RES-001", "Saved progress: the same picture passes; a changed board, hearts or level, or a game_start, fails (controls)", NeedsEnvironment = false)]
    public sealed class ResumeJudge : QATestCase
    {
        static LevelPicture Pic(int hearts, string board, int level = 1) => new LevelPicture { level = level, hearts = hearts, progress = "1 of 4 fossils found", board = board };

        public override IEnumerator Run(QAContext ctx)
        {
            const string board = "bg/part|bg/-|bg/x|bg/redx";
            ctx.Step("the level came back as it was");
            var good = new ResumeRecord { how = "home", before = Pic(1, board), after = Pic(1, board), away = 2 };
            ctx.Assert.Equal(0, ResumeRun.Problems(good).Count, "problems of a level that came back as it was", ResumeRun.Rule);
            ctx.Assert.True(ResumeRun.Says(good).StartsWith("came back as it was after Back to Home: level 1, 1 heart,"), "in words: " + ResumeRun.Says(good), "ResumeRun.Says");

            ctx.Step("controls: what differs is named");
            string First(ResumeRecord r) { var p = ResumeRun.Problems(r); return p.Count == 0 ? "" : p[0].what + ": " + p[0].expected + " / " + p[0].actual; }
            ctx.Assert.Equal("the board after Back to Home: every cell as before (1 of 4 fossils found) / 1 cell(s) changed (1 of 4 fossils found)",
                First(new ResumeRecord { how = "home", before = Pic(1, board), after = Pic(1, "bg/part|bg/-|bg/-|bg/redx") }), "a board that came back different", ResumeRun.Rule);
            ctx.Assert.Equal("the hearts after the game was closed and opened again: 1 heart / 2 hearts",
                First(new ResumeRecord { how = "relaunch", before = Pic(1, board), after = Pic(2, board) }), "the hearts reset", ResumeRun.Rule);
            ctx.Assert.Equal("the level after Back to Home: level 1 / level 2", First(new ResumeRecord { how = "home", before = Pic(1, board), after = Pic(1, board, 2) }), "another level", ResumeRun.Rule);
            ctx.Assert.Equal("game_start after Back to Home: no game_start (a resumed level is not a new game) / 1 sent",
                First(new ResumeRecord { how = "home", before = Pic(1, board), after = Pic(1, board), gameStarts = 1 }), "a resumed level sent game_start", "KB section 6");
            ctx.Assert.Equal("the hearts after Back to Home: 2 hearts / 1 heart",
                First(new ResumeRecord { how = "home", before = Pic(1, board), after = Pic(1, board), planted = true }), "control REG-RESUME-901: one heart more planted", "RULES R8.2");
            ctx.Assert.True(First(new ResumeRecord { how = "home", before = Pic(1, board), stopped = "back" }).StartsWith("the level after Back to Home: the level open within"), "a level that did not open again", "ResumeRun.Problems");

            ctx.Step("cells changed between two pictures");
            ctx.Assert.Equal(0, ResumeRun.CellsChanged(board, board), "same board", "ResumeRun.CellsChanged");
            ctx.Assert.Equal(2, ResumeRun.CellsChanged(board, "bg/-|bg/-|bg/x|bg/-"), "two cells", "ResumeRun.CellsChanged");
            ctx.Assert.Equal(-1, ResumeRun.CellsChanged(board, null), "no board after", "ResumeRun.CellsChanged");
            yield break;
        }
    }

    [QATest("SELF-TRK-004", "Tracking: S2 and S4 run; a proven bug is Known bug, a new failure next to it is FAIL; expectation ids as the scanner's", NeedsEnvironment = false)]
    public sealed class TrkKnownBugs : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ScenarioSpec Case(params string[] actions) => new ScenarioSpec { id = "x", steps = actions.Select((a, i) => new ScenarioStep { step = (i + 1).ToString(), action = a }).ToList() };
            ctx.Step("leaving the app and coming back run as a pair; S2-shaped cases need someone outside the app");
            ctx.Assert.Equal(null, TrackingPlay.NotRunnable(Case("level.load N", "app.unfocus", "app.focus", "level.win")), "S2-shaped case runnable", "D-074");
            ctx.Assert.True(TrackingPlay.NotRunnable(Case("level.load N", "app.unfocus", "level.win"))?.Contains("doesn't bring it back") == true, "leaving without coming back", "TrackingPlay.NotRunnable");
            ctx.Assert.True(TrackingPlay.NotRunnable(Case("level.load N", "app.focus"))?.Contains("doesn't leave it") == true, "coming back without leaving", "TrackingPlay.NotRunnable");
            ctx.Assert.True(TrackingPlay.LeavesApp(Case("level.load N", "app.unfocus", "app.focus")) && !TrackingPlay.LeavesApp(Case("level.load N", "home.back")), "which cases leave the app", "TrackingPlay.LeavesApp");
            ctx.Assert.True(TrackingPlay.NotRunnable(Case("level.load N", "app.relaunch"))?.EndsWith("the phone can't do that by itself yet") == true, "reopening the app in a test case is not a tracking step", "D-074");

            ctx.Step("expectation ids, named as the Code Scanner names them");
            var spec = new ValCheck { param = "context", origin = "spec" }; var sc = new ValCheck { param = "context", origin = "scenario" };
            ctx.Assert.Equal("tracking_plan:param:game_over.context", QAKnownBugs.IdOf("S4-self", "2", "game_over", spec), "an event rule", "the Code Scanner's expectation ids");
            ctx.Assert.Equal("tracking_plan:scenario:S4-self/2/game_over.context", QAKnownBugs.IdOf("S4-self", "2", "game_over", sc), "a test case step", "the Code Scanner's expectation ids");
            ctx.Assert.Equal(null, QAKnownBugs.IdOf("S4-self", "3", "game_start", new ValCheck { param = "(game_start in step 3)", origin = "scenario" }), "a whole-event check has no id", "QAKnownBugs.IdOf");

            var saved = QAKnownBugs.Table;
            try
            {
                QAKnownBugs.Use(new Dictionary<string, string> { ["tracking_plan:param:game_over.context"] = "F-SELF", ["tracking_plan:scenario:S4-self/2/game_over.context"] = "F-SELF" });
                ctx.Step("S4-shaped: Back to Home without context (the proven bug), resume, win: Known bug");
                var id = Guid.NewGuid().ToString();
                var known = new TrackingPlay.Session(ValPlan.Plan, ValPlan.S4, null);
                known.Judge(ValPlan.Start(id), 1, "screen.gameplay");
                var abandon = known.Judge(ValPlan.Abandon(id, false), 5, "screen.home");
                ctx.Assert.True(abandon.verdict == "FAIL" && abandon.checks.Where(k => k.verdict == "FAIL").All(k => k.known == "F-SELF"), "the context checks fail, marked known: " + string.Join("; ", abandon.checks.Where(k => k.verdict == "FAIL").Select(k => k + " known " + k.known)), "RULES R2.2");
                known.Engine.Signal(ValSignal.Screen, 20, "screen.gameplay");
                known.Judge(ValPlan.Win(id, 3), 23, "popup.win"); known.Finish(24);
                var e1 = Catch(() => TrackingPlay.Decide(ctx, known));
                ctx.Assert.True(e1 is QAAssertionException a1 && a1.Finding == "F-SELF" && a1.Message.StartsWith("known bug F-SELF"), "only proven bugs: KNOWN with the finding: " + e1?.Message, "D-074");
                ctx.Assert.True(QAValidatePanel.SendLines(abandon).Any(l => l.Contains("known bug F-SELF")), "the send's ✗ line says known bug", "D-074");

                ctx.Step("the same with a new failure too (a win with another game's ID): FAIL, not Known");
                var mixed = new TrackingPlay.Session(ValPlan.Plan, ValPlan.S4, null);
                mixed.Judge(ValPlan.Start(id), 1, "screen.gameplay"); mixed.Judge(ValPlan.Abandon(id, false), 5, "screen.home");
                mixed.Engine.Signal(ValSignal.Screen, 20, "screen.gameplay");
                mixed.Judge(ValPlan.Win(Guid.NewGuid().ToString(), 3), 23, "popup.win"); mixed.Finish(24);
                var e2 = Catch(() => TrackingPlay.Decide(ctx, mixed));
                ctx.Assert.True(e2 is QAAssertionException a2 && a2.Finding == null && a2.Message.Contains("known bug F-SELF too"), "a new failure next to a known one fails: " + e2?.Message, "RULES R2.2");
            }
            finally { QAKnownBugs.Use(saved); }
            yield break;
        }

        static Exception Catch(Action a) { try { a(); return null; } catch (Exception e) { return e; } }
    }

    [QATest("SELF-KNOWN-002", "A test that finds only a proven bug while it runs is reported KNOWN with that finding", NeedsEnvironment = false, ExpectedResult = "KNOWN")]
    public sealed class KnownWhileRunning : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("fail with a proven finding");
            throw new QAAssertionException("planted known failure", "x", "y", "self", "F-SELF");
        }
    }

    /// WP-AUTO step 4b-c (SIGNATURE_INDEX section 20): a tester's Saved progress case, judged on inline data.
    [QATest("SELF-RES-002", "Saved progress cases: empty means as before, the case's own values and 'sent' are judged, leaving the app is named; a planted wrong fossils FAILS (control)", NeedsEnvironment = false)]
    public sealed class ResumeCaseJudge : QATestCase
    {
        static LevelPicture Pic(int hearts, int found, string board = "a|b|x|-", int level = 3) => new LevelPicture { level = level, hearts = hearts, found = found, total = 5, size = 5, progress = $"{found} of 5 fossils found", board = board };
        static ResumeCase Case(string leave = "home") => new ResumeCase { id = "R-self", title = "self", level = "3", fossils = 2, marks = 1, hearts = 1, leave = leave, board = "as before", gameStart = "not sent", row = "Saved_progress_cases!A2" };
        static string First(ResumeRecord r) { var p = ResumeRun.Problems(r); return p.Count == 0 ? "" : p[0].what + ": " + p[0].expected + " / " + p[0].actual; }

        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("a case read: how it leaves, what it played, empty = as before");
            var r = ResumeRun.FromCase(Case());
            ctx.Assert.True(r.how == "home" && r.caseId == "R-self" && r.moves == "2 fossils found, 1 X marked, 1 heart lost" && r.expect.level == null && !r.expect.anyBoard && !r.expect.gameStartSent, "the record from the case", "ResumeRun.FromCase");
            ctx.Assert.Equal("relaunch", ResumeRun.FromCase(Case("close")).how, "close = the game closed and opened again", "ResumeRun.FromCase");
            ctx.Assert.Equal("app", ResumeRun.FromCase(Case("app")).how, "app = leave the app and come back", "ResumeRun.FromCase");
            ctx.Assert.Equal(3, ResumeRun.LevelOf(Case()), "the case's level", "ResumeRun.LevelOf");
            ctx.Assert.Equal(1, ResumeRun.LevelOf(new ResumeCase { level = "N" }), "N = the template's level 1", "ResumeRun.LevelOf");

            ctx.Step("as before: passes, in words that name the case's moves");
            r.before = Pic(1, 2); r.after = Pic(1, 2);
            ctx.Assert.Equal(0, ResumeRun.Problems(r).Count, "a case that came back as it was", ResumeRun.Rule);
            ctx.Assert.True(ResumeRun.Says(r).StartsWith("came back as it was after Back to Home") && ResumeRun.Says(r).Contains("played before leaving: 2 fossils found"), "in words: " + ResumeRun.Says(r), "ResumeRun.Says");

            ctx.Step("the fossils found are compared too, from the case's row when it gives a value");
            var lessFound = ResumeRun.FromCase(Case()); lessFound.before = Pic(1, 2); lessFound.after = Pic(1, 1, "a|-|x|-");
            ctx.Assert.Equal("the fossils found after Back to Home: 2 fossils / 1 fossil", First(lessFound), "a fossil lost on the way back", ResumeRun.Rule);
            var given = Case(); given.heartsAfter = 2; var g = ResumeRun.FromCase(given); g.before = Pic(1, 2); g.after = Pic(1, 2);
            var gp = ResumeRun.Problems(g);
            ctx.Assert.True(gp.Count == 1 && gp[0].expected == "2 hearts" && gp[0].actual == "1 heart" && gp[0].source.Contains("Saved_progress_cases!A2"), "the case's Hearts after (2) is what is expected: " + First(g), "your Saved progress case");

            ctx.Step("game_start 'sent' and Board 'any' change the rule");
            var sent = Case(); sent.gameStart = "sent"; sent.board = "any";
            var s = ResumeRun.FromCase(sent); s.before = Pic(1, 2); s.after = Pic(1, 2, "-|-|-|-");
            ctx.Assert.Equal("game_start after Back to Home: game_start sent (your case says the level starts again) / none sent", First(s), "no game_start where the case expects one; the board is not compared", "ResumeRun.Problems");
            s.gameStarts = 1;
            ctx.Assert.Equal(0, ResumeRun.Problems(s).Count, "game_start sent as the case expects, the board any", "ResumeRun.Problems");

            ctx.Step("leaving the app is named; a case that can't be played points at its row");
            var app = ResumeRun.FromCase(Case("app")); app.before = Pic(1, 2); app.after = Pic(0, 2);
            ctx.Assert.Equal("the hearts after leaving the app and coming back: 1 heart / 0 hearts", First(app), "the app left", "ResumeRun.HowWords");
            var bad = ResumeRun.FromCase(Case()); bad.stopped = "case"; bad.why = "level 3 has 5 fossils left to find, so finding 5 would win it";
            ctx.Assert.True(ResumeRun.Says(bad).StartsWith("This case can't be played: expected 2 fossils found") && ResumeRun.Problems(bad)[0].source.Contains("change the row"), "in words: " + ResumeRun.Says(bad), "QACaseException");

            ctx.Step("control REG-RC-901: one fossil more planted on the same facts must FAIL");
            var planted = ResumeRun.FromCase(Case()); planted.planted = true; planted.plantedWhat = "fossils"; planted.before = Pic(1, 2); planted.after = Pic(1, 2);
            var e = Catch(() => ResumeRun.Decide(ctx, planted)) as QAAssertionException;
            ctx.Assert.True(e != null && e.Expected == "3 fossils" && e.Actual == "2 fossils" && e.Source.Contains("PLANTED"), "the planted fossils are caught: " + e?.Message, "control REG-RC-901 (RULES R8.2)");
            yield break;
        }

        static Exception Catch(Action a) { try { a(); return null; } catch (Exception e) { return e; } }
    }
}
