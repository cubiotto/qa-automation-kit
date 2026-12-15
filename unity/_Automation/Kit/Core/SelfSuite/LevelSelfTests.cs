using System;
using System.Collections;
using System.Linq;
using QA.Automation.Suites.Levels;

namespace QA.Automation.SelfSuite
{
    // WP-AUTO step 3d self-tests (D-071, SIGNATURE_INDEX section 14.3): the LVL-PLAY template's logic on inline expected
    // results and level records (never the game's), so they run in the Editor too.

    [QATest("SELF-LVL-001", "Every level: which levels are played (the expected results' range, else the game's count), their ids and titles", NeedsEnvironment = false)]
    public sealed class LevelCases : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            QARunSettings.Override = new TestSettingsSpec();   // the defaults: a tester's Test settings must not change these checks
            try {
            ctx.Step("the expected results' range decides, not the game's own count");
            var spec = new LevelSpec { range = new LevelRange { first = 1, last = 60, row = "Level_range!A2" } };
            var (levels, from) = LevelRun.Levels(spec, 61);
            ctx.Assert.Equal(60, levels.Count, "levels played with level_spec 1..60 and a game map count of 61", "D-071 (1)");
            ctx.Assert.True(levels.First() == 1 && levels.Last() == 60, $"from {levels.First()} to {levels.Last()}", "D-071 (1)");
            ctx.Assert.True(from.Contains("levels 1 to 60") && from.Contains("Level_range!A2"), "where the list comes from: " + from, "LevelRun.Levels");

            ctx.Step("a range that starts later keeps its own first level");
            ctx.Assert.Equal("5 6 7", string.Join(" ", LevelRun.Levels(new LevelSpec { range = new LevelRange { first = 5, last = 7 } }, 61).levels), "levels 5..7", "LevelRun.Levels");

            ctx.Step("no Levels in the expected results: the game map's count, said as check by hand");
            var (fallback, why) = LevelRun.Levels(null, 3);
            ctx.Assert.Equal("1 2 3", string.Join(" ", fallback), "levels without level_spec, game count 3", "D-071 (1)");
            ctx.Assert.True(why.Contains("check by hand"), "the fallback says so: " + why, "D-063 words");
            ctx.Assert.Equal(0, LevelRun.Levels(new LevelSpec { range = new LevelRange { first = 4, last = 2 } }, 0).levels.Count, "a broken range and no game count: nothing to play", "LevelRun.Levels");

            ctx.Step("ids, titles and the rule");
            ctx.Assert.Equal("LVL-PLAY-007", LevelRun.Id(7), "the id of level 7", "D-071 (2)");
            ctx.Assert.Equal("LVL-PLAY-060", LevelRun.Id(60), "the id of level 60", "D-071 (2)");
            ctx.Assert.Equal("Level 7 is played to a win", LevelRun.Title(7), "the title of level 7", "plain words");
            ctx.Assert.Equal(8, LevelRun.ExpectedAfter(7), "the level saved after level 7 is won", LevelRun.Rule);
            ctx.Assert.Equal(9, LevelRun.PlantedAfter(7), "the planted level after level 7 (control)", "LVL-PLAY-901");
            } finally { QARunSettings.Override = null; }
            yield break;
        }
    }

    [QATest("SELF-LVL-002", "Every level: judged from what the level did; a planted wrong next level FAILS (control); words for each problem", NeedsEnvironment = false)]
    public sealed class LevelJudge : QATestCase
    {
        static LevelPlayRecord Won(int level, int saved) => new LevelPlayRecord { level = level, expectedAfter = level + 1, opened = true, winPopup = true, savedAfter = saved, seconds = 6.2 };

        public override IEnumerator Run(QAContext ctx)
        {
            QARunSettings.Override = new TestSettingsSpec();   // "within 15 s" = the default time limits
            try {
            ctx.Step("a level opened, won, popup, next level saved, no errors: passed");
            var good = Won(7, 8);
            ctx.Assert.Equal(0, LevelRun.Problems(good).Count, "problems of a good level", "LevelRun.Problems");
            ctx.Assert.Equal("won in 6 s: the win popup came, level 8 is next, no errors", LevelRun.Says(good), "in words", "LevelRun.Says");
            ctx.Assert.True(Catch(() => LevelRun.Decide(ctx, good)) == null, "a good level passes", "LevelRun.Decide");

            ctx.Step("the planted expectation (level + 2) must FAIL on the same facts");
            var planted = Won(7, 8); planted.expectedAfter = LevelRun.PlantedAfter(7); planted.planted = true;
            var e = Catch(() => LevelRun.Decide(ctx, planted)) as QAAssertionException;
            ctx.Assert.True(e != null && e.Expected == "level 9" && e.Actual == "level 8" && e.Source.Contains("PLANTED"), "the planted level is caught: " + e?.Message, "control LVL-PLAY-901 (RULES R8.2)");

            ctx.Step("a wrong saved level fails with both levels named");
            var wrong = Won(7, 7);
            ctx.Assert.True(LevelRun.Says(wrong).StartsWith("The saved level after level 7 is won: expected level 8, but level 7"), "in words: " + LevelRun.Says(wrong), "LevelRun.Says");

            ctx.Step("did not open / no win popup / could not be won / not set to the level");
            var closed = new LevelPlayRecord { level = 12, expectedAfter = 13, stopped = "open" };
            ctx.Assert.True(LevelRun.Says(closed).StartsWith("Level 12 opens and takes input: expected the level open within 15 s, but it did not open"), "in words: " + LevelRun.Says(closed), "LevelRun.Says");
            var noPopup = new LevelPlayRecord { level = 12, expectedAfter = 13, opened = true, stopped = "popup" };
            ctx.Assert.True(LevelRun.Says(noPopup).Contains("the win popup within 15 s, but it did not come"), "in words: " + LevelRun.Says(noPopup), "LevelRun.Says");
            var noWin = new LevelPlayRecord { level = 12, expectedAfter = 13, opened = true, stopped = "win" };
            ctx.Assert.True(LevelRun.Says(noWin).Contains("the level could not be won"), "in words: " + LevelRun.Says(noWin), "LevelRun.Says");
            var notSet = new LevelPlayRecord { level = 12, expectedAfter = 13, stopped = "start" };
            ctx.Assert.True(LevelRun.Says(notSet).Contains("the game did not move to that level"), "in words: " + LevelRun.Says(notSet), "LevelRun.Says");

            ctx.Step("an unexpected error fails a won level, and comes after the main problem");
            var err = Won(3, 4); err.errors = 2; err.firstError = "NullReferenceException: boom";
            ctx.Assert.True(LevelRun.Says(err).Contains("2 errors, the first: NullReferenceException: boom"), "in words: " + LevelRun.Says(err), "RULES R8.3");
            var both = Won(3, 3); both.errors = 1; both.firstError = "x";
            ctx.Assert.True(LevelRun.Says(both).StartsWith("The saved level") && LevelRun.Says(both).EndsWith("(and 1 more problem)"), "two problems: " + LevelRun.Says(both), "LevelRun.Problems order");

            ctx.Step("a report row: the test's own failure when the level itself had no problem");
            ctx.Assert.Equal("unexpected error logged (RULES R8.3): late", LevelRun.Says(good, "FAIL", "unexpected error logged (RULES R8.3): late"), "a level failed by the runner after its row", "LevelRun.Says(record, result, failure)");
            ctx.Assert.True(LevelRun.Says(good, "PASS", null).StartsWith("won in"), "a passed level in its own words", "LevelRun.Says(record, result, failure)");
            } finally { QARunSettings.Override = null; }
            yield break;
        }

        static Exception Catch(Action a) { try { a(); return null; } catch (Exception e) { return e; } }
    }

    /// WP-AUTO step 4b-c (SIGNATURE_INDEX section 20): Level cases judged on inline facts, and Every level's board size.
    [QATest("SELF-LVL-003", "Level cases: =, +1, shows / not shown and unknown words judged; a planted wrong value FAILS (control); Every level checks the board size", NeedsEnvironment = false)]
    public sealed class LevelCaseJudge : QATestCase
    {
        static readonly LevelFact Size = new LevelFact { Word = "board size", Read = () => 6 }, Hint = new LevelFact { Word = "hint", Read = () => 3 },
            Reward = new LevelFact { Word = "chapter reward", Screen = "popup.chapter_reward", Claim = "chapter.claim" };
        static LevelCaseCheck K(string when, string check, string expected) => new LevelCaseCheck { when = when, check = check, expected = expected, row = "Level_cases!E2" };

        public override IEnumerator Run(QAContext ctx)
        {
            QARunSettings.Override = new TestSettingsSpec();
            try {
            ctx.Step("+1 is counted from the value before the level");
            ctx.Assert.Equal("=4", LevelCaseRun.Resolve("+1", 3), "+1 on 3", "LevelCaseRun.Resolve");
            ctx.Assert.Equal("=1", LevelCaseRun.Resolve("-2", 3), "-2 on 3", "LevelCaseRun.Resolve");
            ctx.Assert.Equal(null, LevelCaseRun.Resolve("+1", null), "+1 with nothing read before", "LevelCaseRun.Resolve");
            ctx.Assert.Equal("=6", LevelCaseRun.Resolve("=6", null), "a plain rule stays", "LevelCaseRun.Resolve");

            ctx.Step("numbers: the rule kinds of Tracking events");
            ctx.Assert.Equal("PASS", LevelCaseRun.Judge(K("opened", "board size", "=6"), Size, 6, false, null).verdict, "6 is =6", "RuleEvaluator");
            var five = LevelCaseRun.Judge(K("opened", "board size", "=6"), Size, 5, false, null);
            ctx.Assert.True(five.verdict == "FAIL" && five.actual == "5", "5 is not =6: " + five.expectedWords + " / " + five.actual, "RuleEvaluator");
            ctx.Assert.Equal("PASS", LevelCaseRun.Judge(K("opened", "board size", "range:5..7"), Size, 6, false, null).verdict, "6 is between 5 and 7", "RuleEvaluator");
            var plus = LevelCaseRun.Judge(K("reward claimed", "hint", "+1"), Hint, 3, false, 2);
            ctx.Assert.True(plus.verdict == "PASS" && plus.expectedWords.StartsWith("3 (+1 on the 2"), "+1 on 2 is 3: " + plus.expectedWords, "LevelCaseRun.Judge");
            ctx.Assert.Equal("FAIL", LevelCaseRun.Judge(K("reward claimed", "hint", "+1"), Hint, 2, false, 2).verdict, "no hint given", "LevelCaseRun.Judge");
            ctx.Assert.True(LevelCaseRun.Judge(K("opened", "hint", "=1"), Hint, null, false, null).actual == "not read", "a value not read fails", "LevelCaseRun.Judge");

            ctx.Step("popups: shows / not shown; a word the game can't check");
            ctx.Assert.Equal("PASS", LevelCaseRun.Judge(K("home after win", "chapter reward", "shows"), Reward, null, true, null).verdict, "the reward showed", "LevelCaseRun.Judge");
            var none = LevelCaseRun.Judge(K("home after win", "chapter reward", "shows"), Reward, null, false, null);
            ctx.Assert.True(none.verdict == "FAIL" && none.actual == "no chapter reward came", "no reward: " + none.actual, "LevelCaseRun.Judge");
            ctx.Assert.Equal("FAIL", LevelCaseRun.Judge(K("home after win", "chapter reward", "not shown"), Reward, null, true, null).verdict, "a reward that should not show", "LevelCaseRun.Judge");
            ctx.Assert.True(LevelCaseRun.Judge(K("opened", "colour", "=1"), null, null, false, null).actual.StartsWith("this game can't check \"colour\""), "an unknown word", "game map levelFacts");

            ctx.Step("a case's verdict in words, and the stops");
            var rec = new LevelCaseRecord { id = "L12", level = 12, row = "Level_cases!A2" };
            rec.checks.Add(LevelCaseRun.Judge(K("opened", "board size", "=6"), Size, 6, false, null));
            ctx.Assert.True(LevelCaseRun.Problems(rec).Count == 0 && LevelCaseRun.Says(rec).StartsWith("level 12: 1 fact as expected"), "in words: " + LevelCaseRun.Says(rec), "LevelCaseRun.Says");
            rec.checks.Add(five);
            ctx.Assert.True(LevelCaseRun.Says(rec).StartsWith("Level 12, opened: board size: expected") && LevelCaseRun.Says(rec).EndsWith("but 5"), "in words: " + LevelCaseRun.Says(rec), "LevelCaseRun.Says");
            ctx.Assert.True(LevelCaseRun.Says(new LevelCaseRecord { id = "L61", level = 61, stopped = "missing" }).Contains("the game has no level 61"), "a missing level", "LevelCaseRun.Problems");

            ctx.Step("control LVL-TC-901: the first 'opened' fact planted wrong must FAIL");
            var c = new LevelCase { id = "L12", level = 12, checks = { K("home after win", "chapter reward", "shows"), K("opened", "board size", "=6") } };
            var (copy, i) = LevelCaseRun.Plant(c, w => w == "board size" ? Size : Reward);
            ctx.Assert.True(i == 1 && copy.checks[1].expected == "=-1" && c.checks[1].expected == "=6", "planted on the copy's opened fact", "LevelCaseRun.Plant");
            var p = LevelCaseRun.Judge(copy.checks[1], Size, 6, false, null, planted: true);
            var prec = new LevelCaseRecord { id = "L12", level = 12, planted = true }; prec.checks.Add(p);
            var e = Catch(() => LevelCaseRun.Decide(ctx, prec)) as QAAssertionException;
            ctx.Assert.True(e != null && e.Source.Contains("PLANTED"), "the planted value is caught: " + e?.Message, "control LVL-TC-901 (RULES R8.2)");
            var (popupCopy, j) = LevelCaseRun.Plant(new LevelCase { id = "x", level = 1, checks = { K("home after win", "chapter reward", "shows") } }, w => Reward);
            ctx.Assert.True(j == 0 && popupCopy.checks[0].expected == "not shown", "a popup is flipped", "LevelCaseRun.Plant");

            ctx.Step("Every level: the board size from Level_sizes");
            var spec = new LevelSpec { levels = { new LevelRow { id = 7, size = 6 } } };
            ctx.Assert.True(LevelRun.ExpectedSize(spec, 7) == 6 && LevelRun.ExpectedSize(spec, 8) == null, "the size Level_sizes gives", "LevelRun.ExpectedSize");
            var small = new LevelPlayRecord { level = 7, expectedAfter = 8, opened = true, winPopup = true, savedAfter = 8, seconds = 5, expectedSize = 6, size = 5 };
            ctx.Assert.True(LevelRun.Says(small).StartsWith("The board of level 7: expected 6×6, but 5×5"), "a planted wrong size: " + LevelRun.Says(small), "Level_sizes");
            small.size = 6;
            ctx.Assert.True(LevelRun.Problems(small).Count == 0 && LevelRun.Says(small).Contains("a 6×6 board"), "the right size: " + LevelRun.Says(small), "Level_sizes");
            } finally { QARunSettings.Override = null; }
            yield break;
        }

        static Exception Catch(Action a) { try { a(); return null; } catch (Exception e) { return e; } }
    }
}
