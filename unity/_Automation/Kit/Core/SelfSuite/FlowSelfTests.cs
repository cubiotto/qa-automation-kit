using System;
using System.Collections;
using System.Linq;
using QA.Automation.Suites.Flow;

namespace QA.Automation.SelfSuite
{
    // WP-AUTO step 3b self-tests (D-069, SIGNATURE_INDEX section 14.1): the FLOW-UNLOCK template's logic on the fake unlock
    // probe and the inline spec of UnlockSelfTests (never the game's), so they run in the Editor too.

    [QATest("SELF-FLOW-001", "FLOW unlocks: the levels checked per Feature-unlocks row (before, unlock, last, after last) and how each is reached", NeedsEnvironment = false)]
    public sealed class FlowCases : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var spec = UnlockSelf.Spec; var p = new FakeUnlockProbe();
            p.Booster("locked", "locked"); p.Guide("shown"); p.Interstitial("none");
            string Of(string feature, int count) => string.Join(" ", FlowUnlock.Cases(spec.unlocks.First(u => u.feature == feature), p, count, "screen.gameplay").Select(c => $"{c.Level}:{c.Expected}:{c.Checkpoint}"));

            ctx.Step("a booster: the level before and the unlock level, when a level opens");
            ctx.Assert.Equal("2:locked:gameplay.enter 3:usable:gameplay.enter", Of("booster.hint", 60), "booster.hint unlocks at 3", "D-069 (2)");
            ctx.Step("a feature with an until level: also its last level and the one after it");
            ctx.Assert.Equal("1:hidden:gameplay.enter 2:shown:gameplay.enter 5:shown:gameplay.enter 6:hidden:gameplay.enter", Of("guide.rules", 60), "guide.rules from 2 to 5", "D-069 (2)");
            ctx.Step("a feature read when the level changes: reached by a win, so never level 1");
            ctx.Assert.Equal("5:none:level.change 6:shown:level.change", Of("ads.interstitial", 60), "ads.interstitial from 6", "D-069 (2)");
            ctx.Step("levels past the game's last level are left out");
            ctx.Assert.Equal("1:hidden:gameplay.enter 2:shown:gameplay.enter 5:shown:gameplay.enter", Of("guide.rules", 5), "guide.rules in a 5-level game", "D-069 (2)");
            ctx.Assert.Equal("5:none:level.change", Of("ads.interstitial", 5), "ads.interstitial in a 5-level game", "D-069 (2)");
            ctx.Step("a feature the probe doesn't read has no case (the test is SKIPPED, not passed)");
            var unread = new UnlockSpec { feature = "booster.unknown", unlockLevel = 3, before = "locked", after = "usable" };
            ctx.Assert.Equal(0, FlowUnlock.Cases(unread, p, 60, "screen.gameplay").Count, "cases of a feature no probe reads", "FlowUnlock.CheckpointOf");
            ctx.Step("the feature's tutorial is left not done at the level before (must not show) and the unlock level (must show)");
            var hint = spec.unlocks.First(u => u.feature == "booster.hint");
            var tut = string.Join(" ", FlowUnlock.Cases(hint, p, 60, "screen.gameplay").Select(c => $"{c.Level}:{FlowUnlock.TutorialOf(hint, c, p, "screen.gameplay") ?? "-"}"));
            ctx.Assert.Equal("2:tut.booster_hint 3:tut.booster_hint", tut, "the tutorial per booster.hint case", "owner 2026-10-08: see the tutorial show, then the icon");
            var guide = spec.unlocks.First(u => u.feature == "guide.rules");
            ctx.Assert.True(FlowUnlock.Cases(guide, p, 60, "screen.gameplay").All(c => FlowUnlock.TutorialOf(guide, c, p, "screen.gameplay") == null), "a row without a tutorial leaves every tutorial done", "FlowUnlock.TutorialOf");
            ctx.Assert.True(FlowUnlock.Title(spec.unlocks[0]).Contains("locked before level 3, usable from level 3"), "the title says the row: " + FlowUnlock.Title(spec.unlocks[0]), "FlowUnlock.Title");
            ctx.Assert.True(FlowUnlock.Title(spec.unlocks[1]).EndsWith("to 5, then hidden again"), "an until level in the title: " + FlowUnlock.Title(spec.unlocks[1]), "FlowUnlock.Title");
            yield break;
        }
    }

    [QATest("SELF-FLOW-002", "FLOW unlocks: judged by the Live Check's rule; a planted wrong unlock level FAILS (control); results decided", NeedsEnvironment = false)]
    public sealed class FlowJudge : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var spec = UnlockSelf.Spec; var p = new FakeUnlockProbe();

            ctx.Step("level 2: the booster locked with its label, both passed");
            p.Level = 2; p.Booster("locked", "locked");
            var (_, rows) = FlowUnlock.Judge(spec, p, "booster.hint", "gameplay.enter", 1, 2, "screen.gameplay");
            ctx.Assert.Equal("booster.hint PASS | booster.hint.label PASS", UnlockSelf.Rows(rows), "rows at level 2 (only the feature and its label)", "UnlockCheckpoints");
            ctx.Assert.True(FlowUnlock.Says(rows[0]).EndsWith("at level 2: locked, as expected"), "in words: " + FlowUnlock.Says(rows[0]), "FlowUnlock.Says");

            ctx.Step("level 3: usable, passed; the planted row (expected from level 4) must FAIL at the same level");
            p.Level = 3; p.Booster("usable", "usable");
            ctx.Assert.Equal("booster.hint PASS", UnlockSelf.Rows(FlowUnlock.Judge(spec, p, "booster.hint", "gameplay.enter", 2, 3, "screen.gameplay").rows), "rows at level 3", "UnlockCheckpoints");
            var planted = FlowUnlock.PlantLevel(spec, "booster.hint");
            ctx.Assert.Equal(4, planted.unlocks.First(u => u.feature == "booster.hint").unlockLevel, "the planted unlock level", "FlowUnlock.PlantLevel");
            ctx.Assert.Equal(3, spec.unlocks.First(u => u.feature == "booster.hint").unlockLevel, "the real expected results are untouched", "FlowUnlock.PlantLevel copies");
            var bad = FlowUnlock.Judge(planted, p, "booster.hint", "gameplay.enter", 3, 3, "screen.gameplay").rows;
            ctx.Assert.Equal("booster.hint FAIL", UnlockSelf.Rows(bad), "planted wrong unlock level at level 3", "control FLOW-UNLOCK-901 (RULES R8.2)");
            ctx.Assert.True(FlowUnlock.Says(bad[0]).Contains("expected locked, but the game rule says usable"), "in words: " + FlowUnlock.Says(bad[0]), "FlowUnlock.Says");

            ctx.Step("the full-screen ad after the win to level 6, judged on the game rule");
            p.Level = 6; p.Interstitial("shown");
            ctx.Assert.Equal("ads.interstitial PASS", UnlockSelf.Rows(FlowUnlock.Judge(spec, p, "ads.interstitial", "level.change", 4, 6, "popup.win").rows), "the full-screen ad at level 6", "UnlockCheckpoints");

            ctx.Step("the test's result: a FAIL fails it with expected and actual; only skipped checks skip it");
            var failed = Catch(() => FlowUnlock.Decide(ctx, bad, planted.unlocks[0]));
            ctx.Assert.True(failed is QAAssertionException a && a.Expected == "locked" && a.Actual.Contains("usable"), "a failed check fails the test: " + failed?.Message, "RULES R7.8");
            p.Level = 2; p.Booster("locked", "locked", skip: "the first-gameplay tutorial hides the booster bar");
            var skipped = FlowUnlock.Judge(spec, p, "booster.hint", "gameplay.enter", 5, 2, "screen.gameplay").rows;
            ctx.Assert.True(Catch(() => FlowUnlock.Decide(ctx, skipped, spec.unlocks[0])) is QASkipException, "only skipped checks: the test is SKIPPED", "FlowUnlock.Decide");
            ctx.Assert.True(Catch(() => FlowUnlock.Decide(ctx, rows, spec.unlocks[0])) == null, "passed checks: the test passes", "FlowUnlock.Decide");
            yield break;
        }

        static Exception Catch(Action a) { try { a(); return null; } catch (Exception e) { return e; } }
    }
}
