using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace QA.Automation.SelfSuite
{
    // SDK self-test suite (EXECUTION_PLAN WP-04, RULES R8.2). Tests marked ExpectedResult are negative controls:
    // they plant a violation and the run is only correct if they turn red. None of them touches the game.

    [QATest("SELF-ASSERT-001", "Equal, True and InRange pass on matching values", NeedsEnvironment = false)]
    public sealed class AssertionsPass : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("assert equal/true/range on good values");
            ctx.Assert.Equal(3, 1 + 2, "sum", "arithmetic");
            ctx.Assert.Equal("classic", "classic", "game_mode", "tracking_plan");
            ctx.Assert.True(true, "flag", "self");
            ctx.Assert.InRange(0, 100, 42, "percent", "self");
            yield break;
        }
    }

    [QATest("SELF-ASSERT-002", "Planted Equal violation turns red with an R7.8 message", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class EqualViolation : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("assert context = -1 on a planted value 0");
            ctx.Assert.Equal(-1, 0, "game_over.context", "Tracking_event!H18 (planted)");
            yield break;
        }
    }

    [QATest("SELF-ASSERT-003", "Planted InRange violation turns red", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class RangeViolation : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("assert time_spent in 0..60 on 3600");
            ctx.Assert.InRange(0, 60, 3600, "time_spent", "planted");
            yield break;
        }
    }

    [QATest("SELF-TIMEOUT-001", "WaitUntil on a condition that never holds times out and turns red", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class WaitTimeout : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("wait 2 s for a condition that is never true");
            yield return ctx.WaitUntil("the impossible condition", () => false, 2f);
        }
    }

    [QATest("SELF-TIMEOUT-002", "A test over its deadline is stopped and turns red", NeedsEnvironment = false, ExpectedResult = "FAIL", TimeoutSec = 2f)]
    public sealed class TestDeadline : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("loop past the 2 s test deadline");
            while (true) yield return null;
        }
    }

    [QATest("SELF-EXCEPTION-001", "An exception thrown in a nested step is captured and turns red", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class NestedException : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("run a nested step that throws");
            yield return Level1();
        }
        static IEnumerator Level1() { yield return null; yield return Level2(); }
        static IEnumerator Level2() { yield return null; throw new InvalidOperationException("planted exception two levels deep"); }
    }

    [QATest("SELF-YIELD-001", "Unity's WaitForSeconds (scaled time) is rejected and turns red", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class RejectScaledWait : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("yield WaitForSeconds");
            yield return new WaitForSeconds(0.1f);
        }
    }

    [QATest("SELF-LOG-001", "An unexpected Error log during a passing test turns it red (RULES R8.3)", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class UnexpectedErrorLog : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("log a planted, non-allowlisted error");
            Debug.LogError("[QA][selftest] planted unexpected error");
            yield return null;
        }
    }

    [QATest("SELF-LOG-002", "An allowlisted Error log doesn't fail the test", NeedsEnvironment = false)]
    public sealed class AllowlistedErrorLog : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("log an allowlisted error");
            Debug.LogError("[QA][selftest] allowlisted planted error");
            yield return null;
        }
    }

    [QATest("SELF-KNOWN-001", "A failure on a documented finding is reported KNOWN, not FAIL", NeedsEnvironment = false, KnownIssue = "F-SELF", ExpectedResult = "KNOWN")]
    public sealed class KnownIssueFailure : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("fail on purpose under a known issue");
            ctx.Assert.Equal(true, false, "known behaviour", "F-SELF (planted)");
            yield break;
        }
    }

    [QATest("SELF-ASSIST-001", "A human step in unattended mode is SKIPPED, not failed", NeedsEnvironment = false, ExpectedResult = "SKIPPED")]
    public sealed class AssistUnattended : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            // this control checks the no-person path; in assisted mode SELF-ASSIST-002/003 cover the prompt
            if (ctx.Mode == RunMode.Assisted) throw new QASkipException("covers the no-person path only (assisted mode: see SELF-ASSIST-002/003)");
            ctx.Step("ask for a human step");
            yield return ctx.Assist("tap Continue on the purchase sheet", 5f);
        }
    }

    [QATest("SELF-ASSIST-002", "The T2 prompt appears and a person's Done continues the test", NeedsEnvironment = false, Tier = Tier.T2, TimeoutSec = 150f)]
    public sealed class AssistConfirmed : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("prompt a person and wait for Done");
            yield return ctx.Assist("Tap Done on this card.", 120f);
            ctx.Step("check the prompt is gone and the run continues");
            ctx.Assert.True(QAAssist.PendingTest == null, "prompt cleared after Done", "RULES R1.3");
        }
    }

    [QATest("SELF-ASSIST-003", "An unanswered T2 prompt ends as ASSIST_TIMEOUT", NeedsEnvironment = false, Tier = Tier.T2, ExpectedResult = "ASSIST_TIMEOUT")]
    public sealed class AssistTimesOut : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("prompt with a 6 s limit that nobody answers");
            yield return ctx.Assist("Do NOT tap anything: this prompt must time out by itself in 6 s.", 6f);
        }
    }

    [QATest("SELF-HUD-001", "The run HUD is on screen and shows the running test", NeedsEnvironment = false)]
    public sealed class HudShowsTest : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("wait for the HUD to name this test");
            yield return ctx.WaitUntil("HUD text contains " + ctx.TestId, () => QAHud.Visible && QAHud.Text.Contains(ctx.TestId), 3f);
            QALog.Info("test", "HUD: " + QAHud.Text.Replace("\n", " | "));
        }
    }

    [QATest("SELF-AWAKE-001", "The screen is kept awake while a run is active", NeedsEnvironment = false)]
    public sealed class KeepAwakeDuringRun : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("read the keep-awake state and Screen.sleepTimeout");
            ctx.Assert.True(QAKeepAwake.Active, "keep-awake active during the run", "EXECUTION_PLAN WP-05");
            ctx.Assert.Equal(SleepTimeout.NeverSleep, Screen.sleepTimeout, "Screen.sleepTimeout during the run", "EXECUTION_PLAN WP-05");
            yield break;
        }
    }

    [QATest("SELF-WAIT-001", "WaitUntil passes when the condition turns true after 1 s (unscaled)", NeedsEnvironment = false)]
    public sealed class WaitPasses : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("wait for a condition that becomes true after 1 s");
            var readyAt = Time.realtimeSinceStartup + 1f;
            yield return ctx.WaitUntil("one second passed", () => Time.realtimeSinceStartup >= readyAt, 5f);
            ctx.Assert.True(Time.realtimeSinceStartup >= readyAt, "waited at least 1 s", "self");
        }
    }

    [QATest("SELF-EVENT-001", "WaitEvent finds a captured event with matching params", NeedsEnvironment = false)]
    public sealed class EventFound : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("feed a synthetic event into the probe");
            var e = new CapturedEvent { T = Time.realtimeSinceStartup, Layer = "selftest", Agent = "selftest", Name = "qa_selftest_event", TestId = ctx.TestId };
            e.Params["level_id"] = "7";
            ctx.Events.Add(e);
            ctx.Step("wait for it with a param match");
            yield return ctx.WaitEvent("qa_selftest_event", x => (x.Params["level_id"] as string) == "7", 3f);
            ctx.Assert.Equal("7", ctx.LastEvent.Params["level_id"] as string, "qa_selftest_event.level_id", "self");
        }
    }

    [QATest("SELF-EVENT-002", "WaitEvent for an event that never arrives turns red", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class EventMissing : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("wait 2 s for an event that is never sent");
            yield return ctx.WaitEvent("qa_never_sent", null, 2f);
        }
    }

    [QATest("SELF-SHOT-001", "A screenshot is written into the run folder", NeedsEnvironment = false)]
    public sealed class ScreenshotWritten : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            if (Application.isBatchMode) throw new QASkipException("batchmode has no rendering");
            ctx.Step("capture a screenshot");
            var rel = ctx.Screenshot("selftest");
            string abs = null;
            yield return ctx.WaitUntil("screenshot file written", () =>
            {
                abs = Path.Combine(RunJournal.Folder, "Runs", ctx.Run.runId, rel);
                return File.Exists(abs) && new FileInfo(abs).Length > 1000;
            }, 5f);
            ctx.Assert.True(new FileInfo(abs).Length > 1000, $"{rel} has content", "self");
        }
    }

    [QATest("SELF-JOURNAL-001", "A run resumes after the app is killed and relaunched (RULES R1.5)", NeedsEnvironment = false, Tier = Tier.T3, Relaunches = true, TimeoutSec = 120f)]
    public sealed class JournalResume : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            if (Application.isEditor) throw new QASkipException("Application.Quit is ignored in the Editor");
            if (!ctx.ResumedFromKill)
            {
                ctx.Step("save a marker in the journal, then quit the app (relaunch it by hand or with adb)");
                ctx.SaveState("phase", "before-kill");
                yield return QAWait.Frames(2);
                Application.Quit();
                yield return QAWait.Seconds(60f);
                ctx.Assert.Fail("the app did not quit", "self");
            }
            else
            {
                ctx.Step("after the relaunch: check the marker and the resume count");
                ctx.Assert.Equal("before-kill", ctx.LoadState("phase"), "journal marker", "RunJournal");
                ctx.Assert.True(ctx.Run.resumedCount >= 1, "run.resumedCount >= 1", "RunJournal");
            }
        }
    }
}
