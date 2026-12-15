using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using UnityEngine;

namespace QA.Automation
{
    /// Runs tests on the device (SIGNATURE_INDEX section 2). One instance, DontDestroyOnLoad, created at boot.
    /// Order per run: select tests, probe self-tests (RULES R8.1), environment guard (R4.2, runs that need it),
    /// then each test with a deadline, teardown always, error-log check (R8.3), screenshot on failure (R9.4),
    /// journal after every test (R1.5), and the report (REPORT_FORMATS).
    public sealed class QARunner : MonoBehaviour
    {
        const string Module = "runner";
        public static QARunner Instance { get; private set; }

        public RunState State { get; private set; } = RunState.Idle;
        public RunJournal Journal { get; private set; } = new RunJournal();
        public RunRecord Current { get; private set; }
        public RunRecord LastRun { get; private set; }
        public string LastRunFolder { get; private set; }
        public event Action<TestRecord> TestFinished;
        public event Action<RunRecord> RunFinished;
        public float RunClock => Time.realtimeSinceStartup - _runStartRealtime;
        /// What the HUD shows: tests selected for the run, the running test and its context.
        public int PlannedCount { get; private set; }
        public TestDescriptor CurrentTest { get; private set; }
        public QAContext CurrentContext { get; private set; }
        public RunMode CurrentMode { get; private set; }

        internal void SetWaitingAssist(bool waiting)
        {
            if (waiting && State == RunState.Running) State = RunState.WaitingAssist;
            else if (!waiting && State == RunState.WaitingAssist) State = RunState.Running;
        }

        public static string TriggerPath => Path.Combine(RunJournal.Folder, "trigger.json");
        public static float BootDelaySeconds = 6f;

        float _runStartRealtime;
        bool _stopRequested; string _stopReason;
        string _runFolder;
        readonly Queue<(QAContext ctx, TestRecord rec, string path)> _shots = new Queue<(QAContext, TestRecord, string)>();

        static readonly List<(string name, Func<ProbeRecord> check)> s_probeChecks = new List<(string, Func<ProbeRecord>)>();

        /// Adapters add probe self-tests that must pass before a run that needs the environment (RULES R8.1).
        public static void RegisterProbeCheck(string name, Func<ProbeRecord> check) => s_probeChecks.Add((name, check));

        public static QARunner Ensure()
        {
            if (Instance != null) return Instance;
            var go = new GameObject("QA.Automation.Runner") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<QARunner>();
            return Instance;
        }

        IEnumerator Start()
        {
            StartCoroutine(ScreenshotLoop());
            yield return QAWait.Seconds(BootDelaySeconds);              // let the game boot and the hooks install
            // A run started during the boot delay owns the journal: resuming it now would run it twice
            // (found by the SELF suite in WP-04). Boot-time resume and triggers only apply while idle.
            if (State != RunState.Idle) { QALog.Info(Module, "boot check skipped: a run is already in progress"); yield break; }
            // a Live Validator session killed mid-way resumes first, and owns the saved game state (RULES R15.10)
            if (QAValidator.HasPendingSession) { QAValidator.ResumePending(); yield break; }
            var pending = RunJournal.LoadPending();
            if (pending.HasPending) { QALog.Info(Module, $"pending run {pending.State.runId} found: resuming"); Journal = pending; StartCoroutine(RunRoutine(RequestFrom(pending.State), pending.State)); yield break; }
            if (QAStateGuard.HasSnapshot)
            {
                // a run was killed and not resumed: put the device's own save back (RULES R7.2)
                QALog.Info(Module, "state snapshot without a pending run found: restoring the game state");
                yield return QAStateGuard.RestoreIfAny(null, null);
            }
            if (File.Exists(TriggerPath)) StartFromTrigger();
        }

        public bool StartRun(RunRequest request)
        {
            if (State != RunState.Idle) { QALog.Warn(Module, $"run '{request.Suite}' ignored: a run is already {State}"); return false; }
            if (QAValidator.Active) { QALog.Warn(Module, $"run '{request.Suite}' ignored: a validation session is {QAValidator.State} (stop it first)"); return false; }
            StartCoroutine(RunRoutine(request, null));
            return true;
        }

        public void Stop(string reason) { if (State == RunState.Idle) return; _stopRequested = true; _stopReason = reason; State = RunState.Stopping; QALog.Info(Module, "stop requested: " + reason); }

        void StartFromTrigger()
        {
            try
            {
                var trig = JsonConvert.DeserializeObject<TriggerFile>(File.ReadAllText(TriggerPath));
                File.Delete(TriggerPath);
                var req = new RunRequest
                {
                    Suite = trig.suite, TestIds = trig.testIds, Source = "trigger",
                    Mode = Enum.TryParse<RunMode>(trig.mode ?? "Unattended", true, out var m) ? m : RunMode.Unattended,
                    Tiers = (trig.tiers ?? new[] { "T1" }).Select(t => (Tier)Enum.Parse(typeof(Tier), t, true)).ToArray(),
                    PcHelper = trig.pcHelper,
                };
                QALog.Info(Module, $"trigger file: suite {req.Suite}, tiers {string.Join(",", req.Tiers)}{(req.PcHelper ? ", the PC helps with outside steps" : "")}");
                StartRun(req);
            }
            catch (Exception e) { QALog.Error(Module, "bad trigger file: " + e.Message); try { File.Delete(TriggerPath); } catch { } }
        }

        sealed class TriggerFile { public string suite; public string[] testIds; public string mode; public string[] tiers; public bool pcHelper; }

        static RunRequest RequestFrom(RunJournal.Data d) => new RunRequest
        {
            Suite = d.suite, TestIds = d.testIds, Source = d.source, PcHelper = d.pcHelper,
            Mode = Enum.TryParse<RunMode>(d.mode ?? "unattended", true, out var m) ? m : RunMode.Unattended,
            Tiers = (d.tiers ?? new[] { "T1" }).Select(t => (Tier)Enum.Parse(typeof(Tier), t, true)).ToArray(),
        };

        // ------------------------------------------------------------------ run
        IEnumerator RunRoutine(RunRequest request, RunJournal.Data resume)
        {
            State = RunState.Running; _stopRequested = false; _stopReason = null;
            _runStartRealtime = Time.realtimeSinceStartup;
            CurrentMode = request.Mode; PlannedCount = 0; CurrentTest = null; CurrentContext = null;
            QAPanel.Close();
            QAResultsViewer.Close();
            QAKeepAwake.Begin();
            QAHud.Show();
            Coroutine trace = request.Mode == RunMode.Trace ? StartCoroutine(TraceScreens()) : null;

            var run = new RunRecord
            {
                runId = resume?.runId ?? NewRunId(request.Suite), suite = request.Suite, mode = ResultNames.Of(request.Mode),
                startedUtc = resume?.startedUtc ?? DateTime.UtcNow.ToString("o"), source = request.Source, pcHelper = request.PcHelper,
                tiers = request.Tiers.Select(t => t.ToString()).ToArray(), testIds = request.TestIds,
            };
            Current = run;
            _runFolder = resume?.runFolder ?? Path.Combine(RunJournal.Folder, "Runs", run.runId);
            Directory.CreateDirectory(Path.Combine(_runFolder, "screenshots"));
            if (resume != null) { Journal.MarkResumed(); run.resumedCount = Journal.State.resumedCount; run.tests.AddRange(resume.completed); }
            else Journal.BeginRun(run, request, _runFolder);
            var logStart = LogProbe.Count;
            var eventStart = QAProbes.Events.Mark();
            QALog.Info(Module, $"run {run.runId} {(resume != null ? "resumed #" + run.resumedCount : "started")} ({request.Source}), folder {_runFolder}");

            var selection = Select(request);
            PlannedCount = selection.Count;
            var allowed = new HashSet<Tier>(request.Tiers);
            // a T3 test a person can help with also runs in Assisted mode (D-074)
            bool Allowed(TestDescriptor d) => allowed.Contains(d.Tier) || (d.PersonCanHelp && request.Mode == RunMode.Assisted);
            bool needsEnv = selection.Any(d => d.NeedsEnvironment && Allowed(d));

            // probe self-tests and the environment guard (only when some selected test needs the game's services)
            string abort = null;
            yield return RunProbes(run, needsEnv, r => abort = r);
            if (abort == null && needsEnv) yield return GuardEnvironment(run, r => abort = r);

            if (abort != null)
            {
                run.result = ResultNames.Of(RunResult.Aborted); run.abortReason = abort;
                QALog.Warn(Module, $"run {run.runId} ABORTED: {abort}");
            }
            else
            {
                if (selection.Any(d => Allowed(d) && FixtureList.Split(d.Fixture).Length > 0) && QAGame.Ready)
                    QAStateGuard.CaptureIfNeeded();
                QAUIInput.Install();
                int index = 0;
                foreach (var desc in selection)
                {
                    index++;
                    if (run.tests.Any(t => t.id == desc.Id)) continue;       // completed before a relaunch
                    if (_stopRequested) break;
                    bool interrupted = resume != null && resume.currentTest == desc.Id;
                    if (!Allowed(desc)) { Record(run, NotSelected(desc, request)); continue; }
                    // step 4b-a (D-076): a test the tester switched off in Test settings (never a self-check)
                    var off = QARunSettings.OffReason(desc.Id, desc.ExpectedResult != null);
                    if (off != null) { QALog.Info(Module, $"{desc.Id} SKIPPED: {off}"); Record(run, Skip(desc, off)); continue; }
                    if (interrupted && !desc.Relaunches) { Record(run, Interrupted(desc)); continue; }
                    yield return RunOne(desc, run, request.Mode, interrupted);
                }
                run.result = ResultNames.Of(Decide(run, _stopRequested));
                if (QAStateGuard.HasSnapshot)
                {
                    string restoreError = null;
                    yield return QAStateGuard.RestoreIfAny(null, e => restoreError = e);
                    run.stateRestore = restoreError == null ? "restored" : "FAILED: " + restoreError;
                }
            }
            QAUIInput.Uninstall();

            run.endedUtc = DateTime.UtcNow.ToString("o");
            run.durationSec = Math.Round((ParseUtc(run.endedUtc) - ParseUtc(run.startedUtc)).TotalSeconds, 1);
            string written = null;
            try { written = ReportWriter.Write(run, _runFolder, logStart, eventStart); }
            catch (Exception e) { QALog.Error(Module, "report writing failed: " + e); }
            Journal.EndRun();
            ReportWriter.Prune(Path.Combine(RunJournal.Folder, "Runs"), 20);
            if (trace != null) StopCoroutine(trace);
            QAKeepAwake.End();
            LastRun = run; LastRunFolder = _runFolder; Current = null; CurrentTest = null; CurrentContext = null; State = RunState.Idle;
            var counts = string.Join(" ", run.tests.GroupBy(t => t.result).Select(g => $"{g.Key}={g.Count()}"));
            QALog.Info(Module, $"run {run.runId} {run.result} [{counts}] controls {run.tests.Count(t => t.expectedResult != null && t.controlMatched)}/{run.tests.Count(t => t.expectedResult != null)} -> {written}");
            RunFinished?.Invoke(run);
            if (request.Source == "panel" && written != null) QAResultsViewer.Open(_runFolder);   // show the report where the run was started
        }

        /// Trace mode (RULES R9.4): a screenshot whenever the current screen changes, attached to the running test.
        IEnumerator TraceScreens()
        {
            var last = QAScreens.Current();
            var wait = new WaitForSecondsRealtime(0.25f);
            while (true)
            {
                yield return wait;
                var now = QAScreens.Current();
                if (now == last) continue;
                QALog.Info("trace", $"screen {last} -> {now}");
                last = now;
                if (CurrentContext != null) CurrentContext.Screenshot("screen_" + now);
            }
        }

        List<TestDescriptor> Select(RunRequest request)
        {
            var all = TestRegistry.Discover().Where(d => string.Equals(d.Suite, request.Suite, StringComparison.OrdinalIgnoreCase));
            // step 4b-b: a test id may name one case of a data-driven test (TRK-TC-S6-booster, LVL-PLAY-061): keep the
            // template here and the case after it is expanded
            var ids = request.TestIds != null && request.TestIds.Length > 0 ? request.TestIds : null;
            bool Wanted(string id) => ids.Contains(id);
            bool CaseOf(TestDescriptor d) => ids.Any(x => x.StartsWith(d.Id + "-", StringComparison.Ordinal));
            if (ids != null) all = all.Where(d => Wanted(d.Id) || (typeof(IDataDrivenTest).IsAssignableFrom(d.Type) && CaseOf(d)));
            var list = new List<TestDescriptor>();
            foreach (var d in all)
            {
                if (typeof(IDataDrivenTest).IsAssignableFrom(d.Type))
                {
                    IDataDrivenTest proto = null;
                    try { proto = (IDataDrivenTest)Activator.CreateInstance(d.Type); } catch (Exception e) { QALog.Error(Module, $"{d.Id}: cannot create to expand: {e.Message}"); }
                    if (proto == null) { list.Add(d); continue; }
                    foreach (var c in proto.Expand(null))
                        if (ids == null || Wanted(d.Id) || Wanted(c.Id))
                        list.Add(new TestDescriptor { Id = c.Id, Title = c.Title ?? d.Title, Suite = d.Suite, Tier = d.Tier, Input = d.Input, Fixture = d.Fixture, KnownIssue = d.KnownIssue, ExpectedResult = d.ExpectedResult, NeedsEnvironment = d.NeedsEnvironment, Relaunches = d.Relaunches, PersonCanHelp = d.PersonCanHelp, TimeoutSec = d.TimeoutSec, FailurePicture = d.FailurePicture, Type = d.Type, Data = c.Data, Assembly = d.Assembly });
                }
                else list.Add(d);
            }
            QALog.Info(Module, $"selected {list.Count} test(s) of suite {request.Suite} · {QARunSettings.Describe()}");
            return list;
        }

        IEnumerator RunProbes(RunRecord run, bool needsEnv, Action<string> abort)
        {
            // the log probe must see a line we write now
            var marker = "[QA][selftest] log probe marker " + Guid.NewGuid().ToString("N").Substring(0, 8);
            var mark = LogProbe.Count;
            Debug.Log(marker);
            yield return null;
            var seen = LogProbe.Since(mark).Any(l => l.Message == marker);
            run.probes.Add(new ProbeRecord { name = "log", selfTest = seen ? "PASS" : "FAIL", detail = seen ? "marker line captured" : "marker line not captured" });
            if (!seen) { abort("log probe self-test failed: the probe did not capture its own marker line"); yield break; }

            var strip = TestRegistry.StrippingProblem();
            var baked = TestRegistry.BakedCount;
            run.probes.Add(new ProbeRecord { name = "registry", selfTest = strip == null ? "PASS" : "FAIL",
                detail = strip ?? (baked < 0 ? $"{TestRegistry.Discover().Count} tests discovered; no build manifest (Editor)" : $"{TestRegistry.Discover().Count} tests discovered = build manifest {baked}") });
            if (strip != null) { abort(strip); yield break; }

            if (!needsEnv) { run.probes.Add(new ProbeRecord { name = "game probes", selfTest = "SKIPPED", detail = "no selected test needs the game's services" }); yield break; }
            foreach (var (name, check) in s_probeChecks)
            {
                ProbeRecord r;
                try { r = check(); } catch (Exception e) { r = new ProbeRecord { name = name, selfTest = "FAIL", detail = e.Message }; }
                r.name = r.name ?? name;
                run.probes.Add(r);
                if (r.selfTest == "FAIL") { abort($"probe '{name}' self-test failed: {r.detail}"); yield break; }
            }
        }

        IEnumerator GuardEnvironment(RunRecord run, Action<string> abort)
        {
            var deadline = Time.realtimeSinceStartup + 30f;
            EnvCheck check;
            while (true)
            {
                check = EnvGuard.Check(QAEnvironment.Current(), QAEnvironment.Expected);
                if (check.Problems.Count > 0 || check.Unknown.Count == 0 || Time.realtimeSinceStartup > deadline) break;
                yield return QAWait.Seconds(1f);
            }
            run.probes.Add(new ProbeRecord { name = "environment", selfTest = check.Ok ? "PASS" : "FAIL", detail = check.ToString() });
            if (!check.Ok) abort("environment guard (RULES R4.2): " + check + (check.Unknown.Count > 0 ? " (consent dialog still open, or the game not booted?)" : ""));
        }

        IEnumerator RunOne(TestDescriptor desc, RunRecord run, RunMode mode, bool resumedFromKill)
        {
            var rec = NewRecord(desc);
            rec.tStart = RunClock;
            rec.logFrom = LogProbe.Count;
            Journal.BeginTest(desc.Id, resumedFromKill);
            var ctx = new QAContext(this, desc, rec, run, mode, resumedFromKill);
            CurrentTest = desc; CurrentContext = ctx;
            QALog.Info("test", $"{desc.Id} start: {desc.Title}{(resumedFromKill ? " (resumed after relaunch)" : "")}");
            var t0 = Time.realtimeSinceStartup;

            Exception error = null;
            QATestCase instance = null;
            try { instance = (QATestCase)Activator.CreateInstance(desc.Type); }
            catch (Exception e) { error = new Exception($"cannot create the test class (constructor stripped?): {Unwrap(e).Message}"); }

            if (instance != null)
            {
                var body = new QAScheduler(QAScheduler.WithTimeout(SetupAndRun(instance, ctx), desc.TimeoutSec, $"{desc.Id} to finish within {desc.TimeoutSec} s"));
                while (body.Tick())
                {
                    if (_stopRequested) { error = new Exception("stopped: " + _stopReason); break; }
                    yield return null;
                }
                error = error ?? body.Error;
                var teardown = new QAScheduler(QAScheduler.WithTimeout(instance.Teardown(ctx), 60f, "teardown"));
                while (teardown.Tick()) yield return null;
                if (teardown.Error != null && error == null) error = new Exception("teardown failed: " + Unwrap(teardown.Error).Message);
            }
            if (ctx.SavedTimeScale.HasValue) { Time.timeScale = ctx.SavedTimeScale.Value; ctx.SavedTimeScale = null; }
            QAAssist.Clear();

            error = error == null ? null : Unwrap(error);
            var result = Classify(error);
            ctx.EndStep(result == TestResult.Pass ? "PASS" : ResultNames.Of(result), error?.Message);
            rec.logTo = LogProbe.Count;

            // RULES R8.3: an Error logged during the test fails it unless allowlisted
            foreach (var line in LogProbe.Between(rec.logFrom, rec.logTo).Where(l => l.IsError))
            {
                var allowed = Allowlist.Match(line.Message);
                var list = allowed != null ? run.allowlistedErrors : run.unexpectedErrors;
                var key = line.FirstLine.Length > 200 ? line.FirstLine.Substring(0, 200) : line.FirstLine;
                var ec = list.FirstOrDefault(x => x.message == key);
                if (ec == null) list.Add(ec = new ErrorCount { message = key, firstTest = desc.Id, reason = allowed?.reason });
                ec.count++;
                if (allowed == null && result == TestResult.Pass)
                {
                    result = TestResult.Fail;
                    error = new Exception($"unexpected error logged (RULES R8.3): {key}");
                }
            }

            if (result == TestResult.Fail && !string.IsNullOrEmpty(desc.KnownIssue)) result = TestResult.Known;
            // a test that found only proven bugs while it ran (game map knownBugs, D-074): KNOWN, with that finding
            else if (result == TestResult.Fail && error is QAAssertionException known && known.Finding != null) { result = TestResult.Known; rec.knownIssue = known.Finding; }
            rec.result = ResultNames.Of(result);
            rec.failure = result == TestResult.Pass ? null : error?.Message;
            rec.durationMs = (long)((Time.realtimeSinceStartup - t0) * 1000);
            rec.tEnd = RunClock;
            if (desc.ExpectedResult != null) rec.controlMatched = string.Equals(desc.ExpectedResult, rec.result, StringComparison.OrdinalIgnoreCase);

            if (result == TestResult.Fail || result == TestResult.Known || result == TestResult.AssistTimeout || result == TestResult.Flaky)
            {
                // RULES R9.4; a control that failed as planted shows nothing worth a picture (owner 2026-10-08), and nor does
                // a test judged on what the game sent, not on the screen (tracking, D-070)
                if (desc.FailurePicture && !(desc.ExpectedResult != null && rec.controlMatched))
                {
                    ctx.Screenshot("failure");
                    yield return QAWait.Frames(3);                      // let the end-of-frame capture run
                }
                rec.finding = BuildFinding(desc, rec, run, error, ctx);
            }

            Journal.EndTest(rec);
            run.tests.Add(rec);
            var control = desc.ExpectedResult == null ? "" : rec.controlMatched ? $" (negative control: expected {desc.ExpectedResult} ok)" : $" (negative control: expected {desc.ExpectedResult} MISMATCH)";
            QALog.Info("test", $"{desc.Id} {rec.result} in {rec.durationMs} ms{control}{(rec.failure != null ? ": " + rec.failure : "")}");
            TestFinished?.Invoke(rec);
        }

        static DateTime ParseUtc(string s) => DateTime.Parse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);

        static IEnumerator SetupAndRun(QATestCase t, QAContext ctx)
        {
            yield return t.Setup(ctx);
            yield return t.Run(ctx);
        }

        static Exception Unwrap(Exception e)
        {
            while ((e is QANestedException || e is TargetInvocationException) && e.InnerException != null) e = e.InnerException;
            return e;
        }

        static TestResult Classify(Exception e)
        {
            if (e == null) return TestResult.Pass;
            if (e is QASkipException) return TestResult.Skipped;
            if (e is QAAssistTimeoutException) return TestResult.AssistTimeout;
            if (e.Message.StartsWith("stopped: ")) return TestResult.Incomplete;
            return TestResult.Fail;
        }

        static RunResult Decide(RunRecord run, bool stopped)
        {
            if (stopped) return RunResult.Incomplete;
            foreach (var t in run.tests)
            {
                if (t.expectedResult != null) { if (!t.controlMatched) return RunResult.Fail; continue; }
                if (t.result == "FAIL" || t.result == "FLAKY" || t.result == "ASSIST_TIMEOUT" || t.result == "INCOMPLETE") return RunResult.Fail;
            }
            return RunResult.Pass;
        }

        void Record(RunRecord run, TestRecord rec)
        {
            Journal.EndTest(rec);
            run.tests.Add(rec);
            QALog.Info("test", $"{rec.id} {rec.result}: {rec.failure}");
            TestFinished?.Invoke(rec);
        }

        static TestRecord NewRecord(TestDescriptor d) => new TestRecord
        {
            id = d.Id, title = d.Title, module = d.Suite, tier = ResultNames.Of(d.Tier), input = ResultNames.Of(d.Input),
            fixture = d.Fixture, knownIssue = d.KnownIssue, expectedResult = d.ExpectedResult,
        };

        TestRecord Skip(TestDescriptor d, string why)
        {
            var r = NewRecord(d); r.result = ResultNames.Of(TestResult.Skipped); r.failure = why;
            if (d.ExpectedResult != null) r.controlMatched = string.Equals(d.ExpectedResult, r.result, StringComparison.OrdinalIgnoreCase);
            return r;
        }

        /// A test whose tier the run didn't select. A negative control that didn't run proves nothing either way,
        /// so it's reported as an ordinary SKIPPED test and left out of the control count.
        TestRecord NotSelected(TestDescriptor d, RunRequest request)
        {
            var r = NewRecord(d); r.result = ResultNames.Of(TestResult.Skipped);
            r.failure = $"tier {d.Tier} not selected (run tiers: {string.Join(",", request.Tiers)}; mode {ResultNames.Of(request.Mode)})";
            if (d.ExpectedResult != null) { r.failure += $"; negative control (expects {d.ExpectedResult}) not run"; r.expectedResult = null; }
            return r;
        }

        TestRecord Interrupted(TestDescriptor d)
        {
            var r = NewRecord(d); r.result = ResultNames.Of(TestResult.Fail);
            r.failure = "interrupted: the app was killed or relaunched during this test, and it is not declared Relaunches (not re-run: RULES R7.7)";
            return r;
        }

        FindingRecord BuildFinding(TestDescriptor d, TestRecord rec, RunRecord run, Exception error, QAContext ctx)
        {
            var f = new FindingRecord
            {
                id = !string.IsNullOrEmpty(rec.knownIssue) ? rec.knownIssue : $"NEW-{run.runId}-{run.tests.Count(t => t.finding != null) + 1}",
                title = d.Title, result = rec.result, fixture = d.Fixture, actual = error?.Message,
            };
            if (error is QAAssertionException a) { f.expected = a.Expected; f.actual = a.Actual; f.source = a.Source; }
            if (!string.IsNullOrEmpty(d.Fixture)) f.preconditions.Add("fixture " + d.Fixture);
            foreach (var s in rec.steps) f.repro.Add($"{s.n}. {s.action}{(s.target != null ? " -> " + s.target : "")}");
            f.screenshots.AddRange(rec.screenshots);
            f.logLines = new[] { rec.logFrom, rec.logTo };
            f.eventSeq = QAProbes.Events.Since(ctx.EventMarkAtStart).Select(e => e.Seq).Take(50).ToList();
            return f;
        }

        static string NewRunId(string suite) =>
            $"{DateTime.Now:yyyyMMdd-HHmmss}_{(suite ?? "run").ToLowerInvariant()}_{Application.version}";

        // ------------------------------------------------------------------ screenshots
        internal string RequestScreenshot(QAContext ctx, string label)
        {
            var safe = new string((label ?? "shot").Select(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '_').ToArray());
            var name = $"{ctx.TestId}_s{ctx.StepNumber}_{safe}.png";
            var rel = "screenshots/" + name;
            ctx.Record.screenshots.Add(rel);
            _shots.Enqueue((ctx, ctx.Record, Path.Combine(_runFolder ?? Path.Combine(RunJournal.Folder, "Runs", "adhoc"), "screenshots", name)));
            return rel;
        }

        IEnumerator ScreenshotLoop()
        {
            var eof = new WaitForEndOfFrame();
            while (true)
            {
                yield return eof;
                if (_shots.Count == 0) continue;
                // hide our HUD and prompt for one rendered frame, so the evidence shows the game (RULES R9.4)
                QAOverlays.HiddenForCapture = true;
                yield return null;
                yield return eof;
                while (_shots.Count > 0)
                {
                    var (_, rec, path) = _shots.Dequeue();
                    try
                    {
                        if (Application.isBatchMode) { QALog.Info("shot", "batchmode: no rendering, screenshot skipped: " + Path.GetFileName(path)); rec.screenshots.Remove("screenshots/" + Path.GetFileName(path)); continue; }
                        var tex = ScreenCapture.CaptureScreenshotAsTexture();
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        File.WriteAllBytes(path, tex.EncodeToPNG());
                        Destroy(tex);
                        QALog.Info("shot", "saved " + Path.GetFileName(path));
                    }
                    catch (Exception e) { QALog.Warn("shot", "screenshot failed: " + e.Message); }
                }
                QAOverlays.HiddenForCapture = false;
            }
        }
    }
}
