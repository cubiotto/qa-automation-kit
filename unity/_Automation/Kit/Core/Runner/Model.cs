using System;
using System.Collections;
using System.Collections.Generic;

namespace QA.Automation
{
    public enum TestResult { Pass, Fail, Known, Flaky, Skipped, Blocked, AssistTimeout, Incomplete }
    public enum RunResult { Pass, Fail, Aborted, Incomplete }
    public enum RunMode { Unattended, Assisted, Trace }
    public enum RunState { Idle, Running, WaitingAssist, Stopping }

    public static class ResultNames
    {
        /// Report vocabulary (REPORT_FORMATS section 1).
        public static string Of(TestResult r)
        {
            switch (r)
            {
                case TestResult.AssistTimeout: return "ASSIST_TIMEOUT";
                default: return r.ToString().ToUpperInvariant();
            }
        }
        public static string Of(RunResult r) => r.ToString().ToUpperInvariant();
        public static string Of(RunMode m) => m.ToString().ToLowerInvariant();
        public static string Of(Tier t) => t.ToString();
        public static string Of(InputLevel i) => i == InputLevel.LInput ? "L-INPUT" : "L-API";
    }

    /// Base class of every test (SIGNATURE_INDEX section 2). Identity comes from [QATest], never from the class
    /// name (Beebyte renames classes in Assembly-CSharp). Tests yield IEnumerators, null (next frame) or
    /// CustomYieldInstructions; Unity's WaitForSeconds is not allowed (use QAWait / ctx.Idle, unscaled time).
    public abstract class QATestCase
    {
        /// Default: apply the attribute's Fixture list (RULES R7.1).
        public virtual IEnumerator Setup(QAContext ctx) { yield return ctx.ApplyFixtures(); }
        public abstract IEnumerator Run(QAContext ctx);
        public virtual IEnumerator Teardown(QAContext ctx) { yield break; }
    }

    public sealed class TestCaseInstance { public string Id; public string Title; public object Data; }

    /// A test that expands into several cases (e.g. LVL-PLAY-001..060).
    public interface IDataDrivenTest { IEnumerable<TestCaseInstance> Expand(QAContext ctx); }

    public sealed class TestDescriptor
    {
        public string Id; public string Title; public string Suite;
        public Tier Tier; public InputLevel Input; public string Fixture; public string KnownIssue;
        public string ExpectedResult;        // negative controls only, e.g. "FAIL"
        public bool NeedsEnvironment; public bool Relaunches; public bool PersonCanHelp; public float TimeoutSec = 600f;
        public bool FailurePicture = true;   // false: a failure takes no picture (tracking: the screen proves nothing, D-070)
        public Type Type;
        public object Data;                  // IDataDrivenTest case data
        public string Assembly;
    }

    public sealed class RunRequest
    {
        public string Suite;                 // e.g. "SELF", "CONTRACT"
        public string[] TestIds;             // optional subset
        public RunMode Mode = RunMode.Unattended;
        public Tier[] Tiers = { Tier.T1 };   // tests of other tiers are SKIPPED
        public string Source = "panel";      // panel | console | trigger | editor
        /// The PC serves this run's outside steps (leave, close and reopen the app): runs started by the QA Tool (D-074).
        public bool PcHelper;

        /// The mode decides who is present, and so which tiers run (RULES R1.3): Unattended = T1; Assisted = T1 + T2
        /// (a person answers the prompts); Trace = T1 with a screenshot at every step and screen change (R9.4).
        /// T3 (a PC or a manual relaunch) only when asked for.
        public static RunRequest For(string suite, RunMode mode, bool includeT3, string source = "panel")
        {
            var tiers = new List<Tier> { Tier.T1 };
            if (mode == RunMode.Assisted) tiers.Add(Tier.T2);
            if (includeT3) tiers.Add(Tier.T3);
            return new RunRequest { Suite = suite, Mode = mode, Tiers = tiers.ToArray(), Source = source };
        }

        public static string Describe(RunMode mode)
        {
            switch (mode)
            {
                case RunMode.Assisted: return "T1 + T2 tests. A person stays with the device and answers each prompt.";
                case RunMode.Trace: return "T1 tests, with a screenshot at every step and screen change.";
                default: return "T1 tests only. Nobody needs to be at the device.";
            }
        }
    }

    [Serializable]
    public sealed class StepRecord
    {
        public int n; public string action; public string target;
        public float tStart; public float tEnd; public string result = "PASS"; public string note;
    }

    [Serializable]
    public sealed class FindingRecord
    {
        public string id; public string title; public string result;
        public string fixture; public List<string> preconditions = new List<string>(); public List<string> repro = new List<string>();
        public string expected; public string source; public string actual;
        public List<string> screenshots = new List<string>(); public int[] logLines = new int[2]; public List<int> eventSeq = new List<int>();
    }

    [Serializable]
    public sealed class TestRecord
    {
        public string id; public string title; public string module; public string tier; public string input; public string fixture;
        public string result; public long durationMs; public int retries; public string knownIssue;
        public string expectedResult; public bool controlMatched;          // negative controls (RULES R8.2)
        public string failure;                                             // first failure message (R7.8 form)
        public List<StepRecord> steps = new List<StepRecord>();
        public FindingRecord finding;
        public List<string> screenshots = new List<string>();
        /// Feature-unlock checks made by the test (WP-AUTO step 3b, D-069): the Live Check's rows, shown the same way.
        public List<ValUnlockRow> unlocks = new List<ValUnlockRow>();
        /// Tracking events judged by the test (WP-AUTO step 3c, D-070): the Live Check's rows, and a test case's steps.
        public List<ValRow> tracking = new List<ValRow>();
        public TrackingCaseRecord trackingCase;
        /// One level played to a win (WP-AUTO step 3d, D-071): the report's Levels row.
        public LevelPlayRecord level;
        /// A level left and come back to (WP-AUTO step 3e, D-074): the report's Saved progress row.
        public ResumeRecord resume;
        /// A Level case (WP-AUTO step 4b-c): its facts, each judged at its moment; the report's Level cases row.
        public LevelCaseRecord levelCase;
        /// Who did the test's outside step (leaving or closing the app), in plain words; null when it had none (D-074).
        public string helper;
        public int logFrom; public int logTo;
        public float tStart; public float tEnd;
    }

    /// A test case's steps as an automatic run played them (WP-AUTO step 3c): the report's steps of that case.
    [Serializable]
    public sealed class TrackingCaseRecord
    {
        public string id, title, startState;
        public List<ValStep> steps = new List<ValStep>();
        public List<ValNotSeen> notSeen = new List<ValNotSeen>();

        /// The expected events that never came, once per step and event: "step 2 (level.win): game_over.ID ..." → ("2", "game_over").
        public static List<(string step, string action, string ev)> NotSent(IEnumerable<ValNotSeen> notSeen)
        {
            var list = new List<(string, string, string)>();
            foreach (var n in notSeen ?? new List<ValNotSeen>())
            {
                var w = n?.what ?? "";
                var cut = w.IndexOf("): ", StringComparison.Ordinal); var open = w.IndexOf(" (", StringComparison.Ordinal);
                if (!w.StartsWith("step ", StringComparison.Ordinal) || cut < 0 || open < 0 || open > cut) continue;
                var rest = w.Substring(cut + 3);
                if (rest.StartsWith("no ", StringComparison.Ordinal)) continue;                     // a "must not come" check of a step not reached
                var ev = rest.Split('.', ' ')[0];
                var item = (w.Substring(5, open - 5), w.Substring(open + 2, cut - open - 2), ev);
                if (!list.Contains(item)) list.Add(item);
            }
            return list;
        }
    }

    /// What one level did when an automatic run played it to a win (WP-AUTO step 3d, D-071): the report's Levels row.
    [Serializable]
    public sealed class LevelPlayRecord
    {
        public int level, expectedAfter;
        /// The level opened from Home and took input.
        public bool opened;
        /// The win popup came after the win.
        public bool winPopup;
        /// The saved level once the game moved on after the win (null: never read).
        public int? savedAfter;
        /// Unexpected errors logged while the level was set up and played (RULES R8.3), and the first one.
        public int errors; public string firstError;
        /// From Play to the win popup.
        public double seconds;
        /// Where the level stopped: "start" (the game could not be set to it), "missing" (the game has no such level),
        /// "open", "win", "popup", or null (played through).
        public string stopped;
        public bool planted;
        /// The board size Level_sizes expects for this level (null: not listed), and the one on screen (WP-AUTO step 4b-c).
        public int? expectedSize, size;
    }

    /// What the game showed before a level was left and after it came back (WP-AUTO step 3e, D-074).
    [Serializable]
    public sealed class ResumeRecord
    {
        /// "home" (Back to Home), "app" (the app left and come back to), "relaunch" (the game closed and opened again).
        public string how;
        /// The Saved progress case (WP-AUTO step 4b-c), null for the built-in tests; what was played before leaving, in words.
        public string caseId, moves;
        /// What must come back: null = as just before leaving (the template's rule).
        public ResumeExpect expect;
        /// Why the case could not be played (it asks more than the level allows).
        public string why;
        /// The control's planted value: "hearts" (REG-RESUME-901) or "fossils" (REG-RC-901).
        public string plantedWhat;
        public LevelPicture before, after;
        /// game_start sends between coming back and the level taking input (a resumed board sends none, KB section 6).
        public int gameStarts;
        /// Seconds away (the app in the background, or closed).
        public double away;
        /// Where the test stopped: "start", "part", "leave", "back", "open", or null (played through).
        public string stopped;
        public bool planted;
    }

/// What a Saved progress case expects after coming back (WP-AUTO step 4b-c); a null value is "as before leaving".
    [Serializable]
    public sealed class ResumeExpect
    {
        public int? level, hearts, fossils;
        public bool anyBoard, gameStartSent;
        /// Where the values come from (the sheet row).
        public string source;
    }

    /// A Level case as the phone played it (WP-AUTO step 4b-c): each fact judged at its moment.
    [Serializable]
    public sealed class LevelCaseRecord
    {
        public string id, title, row;
        public int level;
        public List<LevelCaseCheckRecord> checks = new List<LevelCaseCheckRecord>();
        /// Where it stopped: "start", "open", "missing", "win", "popup", "home", "reward", or null (played through).
        public string stopped, why;
        public bool planted;
    }
    [Serializable]
    public sealed class LevelCaseCheckRecord
    {
        public string when, check, expected, row;
        /// What the rule means in words, what was seen, and the verdict (PASS, FAIL, or NOT JUDGED when its moment never came).
        public string expectedWords, actual, verdict;
        public bool planted;
    }

    /// What a level shows now (ILevelPlay.Picture): the level, the hearts, the progress in words and every cell as it is
    /// drawn, so "the same board" needs no knowledge of the game.
    [Serializable]
    public sealed class LevelPicture
    {
        public int level = -1, hearts = -1;
        /// Fossils (or the game's goals) found and to find, and the board's rows (-1 when not read): WP-AUTO step 4b-c.
        public int found = -1, total = -1, size = -1;
        public string progress;
        public string board;
        public override string ToString() => $"level {level}, {QAWords.Plural(hearts, "heart")}, {progress}";
    }

    [Serializable]
    public sealed class ProbeRecord { public string name; public string selfTest; public string detail; }

    [Serializable]
    public sealed class ErrorCount { public string message; public int count; public string firstTest; public string reason; }

    [Serializable]
    public sealed class RunRecord
    {
        public string runId; public string suite; public string suiteVersion = "1"; public string mode;
        public string startedUtc; public string endedUtc; public double durationSec; public int resumedCount;
        public string result; public string abortReason; public string source;
        public bool pcHelper;                // the PC served the outside steps (D-074)
        public string stateRestore;         // null = no fixture changed the save; "restored" or "FAILED: ..." (RULES R7.2)
        public List<TestRecord> tests = new List<TestRecord>();
        public List<ProbeRecord> probes = new List<ProbeRecord>();
        public List<ErrorCount> unexpectedErrors = new List<ErrorCount>();
        public List<ErrorCount> allowlistedErrors = new List<ErrorCount>();
        public List<string> artifacts = new List<string>();
        public string[] tiers;
        public string[] testIds;
    }
}
