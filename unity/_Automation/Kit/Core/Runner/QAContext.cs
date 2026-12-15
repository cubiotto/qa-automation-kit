using System;
using System.Collections;
using System.Linq;
using UnityEngine;

namespace QA.Automation
{
    /// Everything a test gets (SIGNATURE_INDEX section 2). One per test instance.
    public sealed class QAContext
    {
        internal QAContext(QARunner runner, TestDescriptor test, TestRecord record, RunRecord run, RunMode mode, bool resumedFromKill)
        {
            _runner = runner; Test = test; Record = record; Run = run; Mode = mode; ResumedFromKill = resumedFromKill;
            EventMarkAtStart = QAProbes.Events.Mark();
            AdMarkAtStart = QAProbes.Ads.Mark();
        }

        readonly QARunner _runner;
        internal float? SavedTimeScale;

        public TestDescriptor Test { get; }
        public string TestId => Test.Id;
        public object Data => Test.Data;
        public TestRecord Record { get; }
        public RunRecord Run { get; }
        public RunMode Mode { get; }
        public bool ResumedFromKill { get; }
        public QAAssert Assert { get; } = new QAAssert();
        public EventProbe Events => QAProbes.Events;
        public AdProbe Ads => QAProbes.Ads;
        public int EventMarkAtStart { get; }
        public int AdMarkAtStart { get; }
        public CapturedEvent LastEvent { get; private set; }
        public AdEvent LastAd { get; private set; }
        /// Unscaled seconds since the run started (reports use this clock).
        public float Now => _runner.RunClock;

        StepRecord _current;

        /// Starts a numbered step and logs it (RULES R9.1).
        public void Step(string action, string target = null)
        {
            EndStep("PASS");
            _current = new StepRecord { n = Record.steps.Count + 1, action = action, target = target, tStart = Now };
            Record.steps.Add(_current);
            QALog.Info("step", $"{TestId} s{_current.n} {action}{(target != null ? " -> " + target : "")}");
            if (Mode == RunMode.Trace) Screenshot("trace");                  // RULES R9.4
        }

        /// The running step's text, for the HUD.
        public string CurrentStep => _current == null ? null : $"s{_current.n} {_current.action}";

        internal void EndStep(string result, string note = null)
        {
            if (_current == null) return;
            _current.tEnd = Now; _current.result = result;
            if (note != null) _current.note = note;
            _current = null;
        }

        public int StepNumber => Record.steps.Count;

        /// Named condition with a deadline (RULES R7.3, R7.4). Throws QATimeoutException naming the condition.
        public IEnumerator WaitUntil(string what, Func<bool> condition, float timeoutSec)
        {
            var deadline = Time.realtimeSinceStartup + timeoutSec;
            while (!condition())
            {
                if (Time.realtimeSinceStartup > deadline) throw new QATimeoutException(what + TimeoutContext(), timeoutSec);
                yield return null;
            }
            QALog.Info("wait", $"{TestId} ok: {what}");
        }

        /// The game adapter (null when no game adapter is active, e.g. Editor self-tests).
        public IGameAdapter Game => QAGame.Adapter;
        /// L-INPUT for UI: taps through the real EventSystem (installed while the run is active).
        public QAUIInput UI { get { QAUIInput.Install(); return QAUIInput.Instance; } }

        IGameAdapter RequireGame()
        {
            if (QAGame.Adapter == null) throw new QASkipException("needs the game adapter (not active here)");
            return QAGame.Adapter;
        }

        /// Runs a canonical game action (SIGNATURE_INDEX section 4.3) as a numbered step.
        public IEnumerator Do(string actionId, ActionArgs args = null, InputLevel level = InputLevel.LInput)
        {
            var game = RequireGame();
            Step(actionId, args?.ToString() + (level == InputLevel.LApi ? " [L-API]" : ""));
            yield return game.Driver.Do(this, actionId, args, level);
        }

        /// Waits until the screen is visible (canonical id, KB section 5).
        public IEnumerator WaitScreen(string screenId, float timeoutSec)
        {
            var game = RequireGame();
            yield return WaitUntil($"screen {screenId} (now {game.Screens.Describe()})", () => game.Screens.IsVisible(screenId), timeoutSec);
        }

        /// Applies the test's fixtures (attribute Fixture, ';'-separated) in order (RULES R7.1).
        public IEnumerator ApplyFixtures()
        {
            var ids = FixtureList.Split(Test.Fixture);
            if (ids.Length == 0) yield break;
            var game = RequireGame();
            foreach (var id in ids)
            {
                Step("fixture", id);
                yield return game.Fixtures.Apply(this, id);
            }
            QALog.Info("fixture", $"{TestId} applied {string.Join(", ", ids)}: {game.Driver.Snapshot()}");
        }

        /// Waits for a captured analytics event after `since` (default: the start of this test).
        public IEnumerator WaitEvent(string eventName, Func<CapturedEvent, bool> match, float timeoutSec, int? since = null)
        {
            var mark = since ?? EventMarkAtStart;
            CapturedEvent found = null;
            yield return WaitUntil($"event '{eventName}'", () =>
            {
                found = Events.Since(mark).FirstOrDefault(e => e.Name == eventName && (match == null || match(e)));
                return found != null;
            }, timeoutSec);
            LastEvent = found;
        }

        public IEnumerator WaitAd(string kind, string placement, float timeoutSec, int? since = null)
        {
            var mark = since ?? AdMarkAtStart;
            AdEvent found = null;
            yield return WaitUntil($"ad '{kind}'{(placement != null ? " @" + placement : "")}", () =>
            {
                found = Ads.Since(mark).FirstOrDefault(a => a.Kind == kind && (placement == null || a.Placement == placement));
                return found != null;
            }, timeoutSec);
            LastAd = found;
        }

        /// A declared idle window (RULES R7.5): the only place Time.timeScale may be raised. Restored afterwards,
        /// also when the test fails (the runner restores it).
        public IEnumerator Idle(float seconds, float timeScale = 1f)
        {
            if (timeScale != 1f) { SavedTimeScale = SavedTimeScale ?? Time.timeScale; Time.timeScale = timeScale; QALog.Info("wait", $"{TestId} idle {QALog.Num(seconds, "0.#")} s at timeScale {QALog.Num(timeScale, "0.#")}"); }
            try { yield return QAWait.Seconds(seconds); }
            finally { if (SavedTimeScale.HasValue) { Time.timeScale = SavedTimeScale.Value; SavedTimeScale = null; } }
        }

        /// T2: asks the person for one named step, before the step (RULES R1.3). Only Assisted mode has a person:
        /// in Unattended and Trace the test is SKIPPED. ASSIST_TIMEOUT when not confirmed in time; SKIPPED when the
        /// person taps Skip. Confirm with the prompt's Done button or 'qa.ok'.
        public IEnumerator Assist(string instruction, float timeoutSec)
        {
            if (Mode != RunMode.Assisted) throw new QASkipException($"needs a human step, and {ResultNames.Of(Mode)} mode has no person at the device: {instruction}");
            QAAssist.Ask(TestId, instruction, timeoutSec);
            _runner.SetWaitingAssist(true);
            var asked = Time.realtimeSinceStartup;
            try
            {
                while (!QAAssist.Confirmed)
                {
                    if (QAAssist.Declined) throw new QASkipException("the person skipped the step: " + instruction);
                    if (Time.realtimeSinceStartup > QAAssist.Deadline) throw new QAAssistTimeoutException(instruction);
                    yield return null;
                }
                QALog.Info("assist", $"{TestId}: confirmed after {QALog.Num(Time.realtimeSinceStartup - asked, "0.0")} s");
            }
            finally { QAAssist.Clear(); _runner.SetWaitingAssist(false); }
        }

        /// Captures the screen at the end of this frame into screenshots/<testId>_s<step>_<label>.png.
        public string Screenshot(string label) => _runner.RequestScreenshot(this, label);

        /// Per-test state that survives a kill (tests with Relaunches = true).
        public void SaveState(string key, string value) => _runner.Journal.SetTestState(key, value);
        public string LoadState(string key) => _runner.Journal.GetTestState(key);

        string TimeoutContext()
        {
            var last = LogProbe.Last(3).Select(l => l.FirstLine);
            return " | last log: " + string.Join(" / ", last);
        }
    }

    /// The pending T2 prompt. QAAssistPrompt shows it on screen; 'qa.ok' / 'qa.skip' answer it from the console.
    public static class QAAssist
    {
        public static string PendingTest { get; private set; }
        public static string Instruction { get; private set; }
        public static float Deadline { get; private set; }          // realtimeSinceStartup
        public static bool Confirmed { get; private set; }
        public static bool Declined { get; private set; }
        public static float SecondsLeft => PendingTest == null ? 0 : Mathf.Max(0, Deadline - Time.realtimeSinceStartup);

        public static void Ask(string test, string instruction, float timeoutSec)
        {
            PendingTest = test; Instruction = instruction; Confirmed = false; Declined = false;
            Deadline = Time.realtimeSinceStartup + timeoutSec;
            QALog.Info("assist", $"{test}: {instruction} (timeout {QALog.Num(timeoutSec, "0")} s; Done on the prompt or 'qa.ok')");
            QAAssistPrompt.Show();
        }
        public static void Confirm()
        {
            if (PendingTest == null) { QALog.Info("assist", "no human step is waiting"); return; }
            if (!Declined) { Confirmed = true; QALog.Info("assist", $"{PendingTest}: Done"); }
        }
        public static void Decline()
        {
            if (PendingTest == null) { QALog.Info("assist", "no human step is waiting"); return; }
            if (!Confirmed) { Declined = true; QALog.Info("assist", $"{PendingTest}: Skip"); }
        }
        public static void Clear() { PendingTest = null; Instruction = null; Confirmed = false; Declined = false; }
    }
}
