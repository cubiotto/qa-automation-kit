using System;
using System.Collections.Generic;
using System.Linq;

namespace QA.Automation
{
    // Live Validator data (SIGNATURE_INDEX section 3.4). The same objects go into the session journal and into the
    // REPORT_FORMATS section 10 report, so field names are the report's.

    public enum ValSignal { Focus, Unfocus, Screen }

    /// One expectation judged on one event (or on one scenario step).
    [Serializable]
    public sealed class ValCheck
    {
        public string param, rule, expected, actual, source, row, verdict, detail;
        public string origin;                                      // spec | scenario | limits
        public string known;                                       // a FAIL on a proven bug: its finding id (QAKnownBugs, D-074)
        public override string ToString() => $"{param}: {verdict} expected {expected} but was {actual}{(detail != null ? " (" + detail + ")" : "")}";
    }

    /// One captured tracking event and its verdict (REPORT_FORMATS section 10.1).
    [Serializable]
    public sealed class ValRow
    {
        public int seq; public double t; public string @event; public string screen;
        public string verdict;                                     // PASS | FAIL | UNEXPECTED | NOT TESTED (planted rows only, WP-PICK)
        public string step;                                       // scenario step it was judged in, or null
        public string note;                                        // e.g. "not expected by scenario step 3"
        public Dictionary<string, object> @params = new Dictionary<string, object>();
        public List<ValCheck> checks = new List<ValCheck>();
        public List<string> unexpected = new List<string>();
        public bool planted;                                       // qa.val.plant: kept out of counts and result
        public string test;                                        // the automatic test that judged it (WP-AUTO step 3c), else null
        public string screenshot;
        public FindingRecord finding;
    }

    /// An event as a scenario step saw it: what =event(name@step).param reads, also after a relaunch.
    [Serializable]
    public sealed class ValEventRef { public int seq; public double t; public Dictionary<string, object> @params = new Dictionary<string, object>(); }

    [Serializable]
    public sealed class ValStep
    {
        public string step, action, row;
        public string status = "pending";                          // pending | current | done
        public double? currentT;                                   // when it became the current step
        public double? anchorT; public string anchorHow;           // its time for =elapsed (scenario rules)
        public string closedHow;
        public Dictionary<string, ValEventRef> events = new Dictionary<string, ValEventRef>();
        public List<ValCheck> checks = new List<ValCheck>();       // step-level checks (the absent ones at close)
    }

    [Serializable] public sealed class ValNotSeen { public string what, source; }
    [Serializable] public sealed class ValUnexpected { public string what; public int count; }

    [Serializable]
    public sealed class ValCounts
    {
        public int pass, fail, warn, skipped, pending, notSeen, unexpected;
        public int notTested;                                      // WP-PICK: events in the game code not picked, or unticked (quiet)
        public override string ToString() => $"PASS {pass} · FAIL {fail} · PENDING {pending} · NOT SEEN {notSeen} · UNEXPECTED {unexpected}" +
                                             (warn > 0 ? $" · WARN {warn}" : "") + (skipped > 0 ? $" · skipped {skipped}" : "") + (notTested > 0 ? $" · not tested {notTested}" : "");
    }

    /// What the journal keeps of the engine.
    [Serializable]
    public sealed class ValEngineState
    {
        public List<ValRow> rows = new List<ValRow>();
        public List<ValStep> steps = new List<ValStep>();
        public int current;
        public bool finished;
        public List<ValNotSeen> notSeen = new List<ValNotSeen>();
        public List<string> seen = new List<string>();
        public Dictionary<string, int> unexpected = new Dictionary<string, int>();
        public Dictionary<string, int> notTested = new Dictionary<string, int>();   // WP-PICK: event → how many arrived (quiet)
    }

    /// Result of the instrument self-test before a session (RULES R15.11).
    public sealed class ValSelfTest
    {
        public bool Ok;
        public List<ProbeRecord> Checks = new List<ProbeRecord>();
        public string Reason;                                      // first failure, when not Ok
        public override string ToString() => Ok ? $"self-test PASS ({Checks.Count} checks)" : "self-test FAIL: " + Reason;
    }

    public enum ValTutorials { AsIs, Done, Fresh }

    public sealed class ValStartOptions
    {
        public string ScenarioId;                                  // null = free play
        public int FixtureLevel;                                   // 0 = no fixture (RULES R15.5: only when picked)
        public ValTutorials Tutorials = ValTutorials.AsIs;
        public string Source = "panel";                            // panel | console
        /// WP-UX F1: the fixture list that sets a test case's start state up (IStateFixtures.ForStartState); replaces
        /// FixtureLevel and Tutorials when set. Null = the owner's own choice below (or "Start anyway").
        public string StartState;
        /// Step 4b-d: the topics to watch (QAWatch ids); null = everything.
        public List<string> Watch;
        public string FixtureText =>
            !string.IsNullOrEmpty(StartState) ? StartState :
            FixtureLevel <= 0 && Tutorials == ValTutorials.AsIs ? null :
            string.Join(";", new[] { FixtureLevel > 0 ? "level_" + FixtureLevel : null, Tutorials == ValTutorials.Done ? "tutorials_done" : Tutorials == ValTutorials.Fresh ? "tutorials_fresh" : null }.Where(s => s != null));
    }

    /// A spec saved while the session ran (WP-V3): events after t are judged by that revision.
    [Serializable]
    public sealed class ValSpecChange { public double t; public string name, origin; public int revision; }

    /// The session as the journal stores it (QAAutomation/validation_journal.json).
    [Serializable]
    public sealed class ValSessionData
    {
        public string runId, runFolder, startedUtc, scenarioId, source, fixture, stoppedReason;
        public string startNeeded;                                 // WP-UX F1: the test case's start state (fixture name), or null
        public bool startSetUp;                                    // true when the tool set that start state up
        public int resumedCount;
        public bool stateCaptured;
        public List<ProbeRecord> selfTest = new List<ProbeRecord>();
        public List<Dictionary<string, string>> specs = new List<Dictionary<string, string>>();
        public ValEngineState engine = new ValEngineState();
        public List<string> screens = new List<string>();          // recent screen changes, for the repro steps
        public List<ValSpecChange> specChanges = new List<ValSpecChange>();   // WP-V3: specs saved during the session
        public UnlockEngineState unlocks = new UnlockEngineState();           // WP-V4: unlock checkpoints (REPORT_FORMATS 10.2)
        /// Step 4b-d: the topics watched (null = everything), the sends of events not watched (event → count), and the
        /// levels left mid-way and come back to while playing (Saved progress).
        public List<string> watch;
        public Dictionary<string, int> notWatched = new Dictionary<string, int>();
        public List<ValResumeRow> resume = new List<ValResumeRow>();
        /// Step 4b-e: the game rules judged while playing (Game rules).
        public List<ValRuleRow> rules = new List<ValRuleRow>();
    }

    /// One game rule judged for one feature at one moment (step 4b-e, SIGNATURE_INDEX section 22).
    public sealed class ValRuleRow
    {
        public int id;
        public double t;
        public string rule, feature, name, when, change, row;
        /// The value before (from the save, else as last drawn), what the rule makes of it (null for a range or a list).
        public int? before, expected;
        public string expectedText;
        /// The readings after (null = not read: not asked, not on screen, not sent); asked = the readings the rule wants.
        public int? screen, save, stored, @event;
        public List<string> asked = new List<string>();
        public string screenHow;
        /// PASS · FAIL · NOT SEEN (a reading never showed up; never fails a session) · SKIPPED (the moment was moot)
        public string verdict, says, screenshot;
        public bool planted;
    }

    /// A level left mid-way and come back to during a Live Check (step 4b-d, the 3e rule).
    public sealed class ValResumeRow
    {
        public int id;
        public double t, away;
        /// "home" (the level left for Home or another screen), "app" (the app went to the background).
        public string how;
        public LevelPicture before, after;
        public int gameStarts;
        public string verdict, says, screenshot;
        public bool planted;
    }
}
