using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace QA.Automation
{
    /// The Live Validator session (SIGNATURE_INDEX section 3.4, RULES R15). The owner plays by hand; every tracking
    /// event the recorder captures is judged when it arrives. A session is a run (R15.10): it has its own journal
    /// (QAAutomation/validation_journal.json, written after every row, so a killed session resumes at the next
    /// launch) and writes the REPORT_FORMATS section 10 report into Runs/<runId>/.
    /// Passive observer (R15.5): it writes no game state, except the level fixture the owner picks explicitly,
    /// and then the save is captured first and put back at the end (R7.2).
    public static class QAValidator
    {
        const string Module = "val";

        static QAValidator() { SpecStore.Saved += OnSpecSaved; }

        /// WP-V3: a spec saved while a session runs. New event rules apply to the next events; the change is kept in
        /// the journal and the report. Scenario steps stay as the session started.
        static void OnSpecSaved(string name, int revision)
        {
            if (!Running || Session == null || Engine == null) return;
            var origin = SpecStore.Origin(name);
            Session.specChanges.Add(new ValSpecChange { t = Now, name = name, origin = origin, revision = revision });
            Session.specs.AddRange(SpecStore.Describe(new[] { name }));
            if (name == "tracking_plan") Engine.UsePlan(QASpecs.Tracking);
            if (name == "unlock_flow") QAUnlockMonitor.OnSpecSaved();                  // WP-V4: the next checkpoints
            QALog.Info(Module, $"{name} {origin} applied at {QALog.Num(Math.Round(Now, 1))} s: the next events are judged by it" + (name == "tracking_plan" && Engine.Scenario != null ? " (scenario steps apply from the next session)" : ""));
            SaveJournal(); Notify();
        }
        /// Marks a planted event. Never judged as a game event (EventValidator.IsJudged).
        public const string PlantedParam = "qa_planted";
        public const string LivePlant = "live";

        public static string JournalPath => Path.Combine(RunJournal.Folder, "validation_journal.json");

        /// Sends an event through the capture path as the game would, never to the network (the adapter sets it).
        public static Func<string, Dictionary<string, object>, bool> PlantEvent;
        static readonly List<(string name, Func<ProbeRecord> check)> s_instruments = new List<(string, Func<ProbeRecord>)>();
        public static void RegisterInstrument(string name, Func<ProbeRecord> check) { s_instruments.RemoveAll(x => x.name == name); s_instruments.Add((name, check)); }

        /// idle | self-test | fixture | running | stopping
        public static string State { get; private set; } = "idle";
        public static bool Active => State != "idle";
        public static bool Running => State == "running";
        public static bool HasPendingSession => File.Exists(JournalPath);
        public static ValSessionData Session { get; private set; }
        public static ValidationEngine Engine { get; private set; }
        public static ValSelfTest LastSelfTest { get; private set; }
        public static string LastError { get; private set; }
        public static string LastReportFolder { get; private set; }
        public static ValRow LastRow { get; private set; }
        public static float LastFailAt { get; private set; } = -100f;           // realtime, for the bar's red flash
        internal static void MarkFail() => LastFailAt = Time.realtimeSinceStartup;

        /// The session result: FAIL when a tracking check or an unlock checkpoint failed (planted rows excluded).
        public static string Result => Engine == null ? "PASS" : Engine.Result == "FAIL" || QAUnlockMonitor.Engine?.Result == "FAIL" || QALiveResume.Counts(Session).fail > 0 || GameRulesEngine.Count(Session?.rules).fail > 0 ? "FAIL" : Engine.Result;
        public static event Action Changed;

        static Host s_host;
        static int s_mark;
        static int s_logStart, s_eventStart;
        static DateTime s_startedUtc;
        static bool s_dirty;

        /// Session seconds now (wall clock, so it keeps counting across a relaunch).
        public static double Now => Session == null ? 0 : (DateTime.UtcNow - s_startedUtc).TotalSeconds;
        static double SessionTimeOf(CapturedEvent e) => Math.Max(0, Now - (Time.realtimeSinceStartup - e.T));

        static Host EnsureHost()
        {
            if (s_host != null) return s_host;
            var go = new GameObject("QA.Automation.Validator") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            s_host = go.AddComponent<Host>();
            return s_host;
        }

        static void Notify() { try { Changed?.Invoke(); } catch (Exception e) { QALog.Warn(Module, "listener failed: " + e.Message); } }

        // ------------------------------------------------------------------ start
        /// Starts a session: self-test, the optional fixture, then live judging. Null when started, else why not.
        public static string Start(ValStartOptions options)
        {
            options = options ?? new ValStartOptions();
            string why = null;
            if (Active) why = $"a validation session is already {State}";
            else if (QARunner.Instance != null && QARunner.Instance.State != RunState.Idle) why = "a test run is in progress: stop it first";
            else if (QASpecs.Tracking == null) why = "no tracking_plan in this build or on this device";
            else if (options.ScenarioId != null && QASpecs.Tracking.scenarios.All(s => s.id != options.ScenarioId))
                why = $"no scenario '{options.ScenarioId}' in tracking_plan (known: {string.Join(", ", QASpecs.Tracking.scenarios.Select(s => s.id))})";
            else if (options.FixtureText != null && !QAGame.Ready) why = "a fixture needs the game adapter";
            if (why != null) { LastError = why; QALog.Warn(Module, "start refused: " + why); Notify(); return why; }
            LastError = null;
            EnsureHost().StartCoroutine(StartRoutine(options, null));
            return null;
        }

        /// qa.val.selftest: the instrument self-test alone, without a session.
        public static void RunSelfTestOnly()
        {
            if (Active) { QALog.Info(Module, $"selftest: a session is {State}; its self-test ran at start: {LastSelfTest}"); return; }
            EnsureHost().StartCoroutine(ValidatorSelfTest.Run(QASpecs.Tracking, PlantEvent, s_instruments, QAProbes.Events, new LiveRuleContext(), r =>
            {
                LastSelfTest = r;
                foreach (var c in r.Checks) QALog.Info(Module, $"selftest {c.name}: {c.selfTest} {c.detail}");
                Notify();
            }));
        }

        /// Called once at boot by the runner when a session journal is on disk (RULES R15.10: survives a kill).
        public static void ResumePending()
        {
            if (Active || !HasPendingSession) return;
            ValSessionData data;
            try { data = JsonConvert.DeserializeObject<ValSessionData>(File.ReadAllText(JournalPath)); }
            catch (Exception e) { QALog.Warn(Module, "unreadable session journal ignored: " + e.Message); TryDelete(JournalPath); return; }
            QALog.Info(Module, $"pending session {data.runId} found: resuming");
            EnsureHost().StartCoroutine(StartRoutine(new ValStartOptions { ScenarioId = data.scenarioId, Source = data.source }, data));
        }

        static IEnumerator StartRoutine(ValStartOptions options, ValSessionData resume)
        {
            State = "self-test"; Notify();
            ValSelfTest st = null;
            yield return ValidatorSelfTest.Run(QASpecs.Tracking, PlantEvent, s_instruments, QAProbes.Events, new LiveRuleContext(), r => st = r);
            if (st != null && st.Ok)                                          // WP-V4: the unlock instruments too
                foreach (var c in QAUnlockMonitor.SelfTest())
                {
                    st.Checks.Add(c);
                    QALog.Info(Module, $"selftest {c.name}: {c.selfTest} {c.detail}");
                    if (c.selfTest != "PASS" && st.Reason == null) { st.Reason = $"{c.name}: {c.detail}"; st.Ok = false; }
                }
            if (st != null && st.Ok && QAGameRules.AnyWatched(resume != null ? resume.watch : options.Watch))   // step 4b-e
                foreach (var c in QAGameRules.SelfTest())
                {
                    st.Checks.Add(c);
                    QALog.Info(Module, $"selftest {c.name}: {c.selfTest} {c.detail}");
                    if (c.selfTest != "PASS" && st.Reason == null) { st.Reason = $"{c.name}: {c.detail}"; st.Ok = false; }
                }
            LastSelfTest = st;
            if (st == null || !st.Ok)
            {
                LastError = "instrument self-test failed, so the session didn't start: " + (st?.Reason ?? "no result");
                QALog.Warn(Module, LastError);
                WriteAborted(options, resume, st);
                if (resume != null && resume.stateCaptured) yield return RestoreSave(null);   // put the owner's save back
                State = "idle"; Notify();
                yield break;
            }

            var plan = QASpecs.Tracking;
            var scenario = options.ScenarioId == null ? null : plan.scenarios.FirstOrDefault(s => s.id == options.ScenarioId);
            if (resume == null)
            {
                Session = new ValSessionData
                {
                    runId = NewRunId(), startedUtc = DateTime.UtcNow.ToString("o"), scenarioId = options.ScenarioId, source = options.Source,
                    fixture = options.FixtureText,
                    startNeeded = string.IsNullOrEmpty(scenario?.fixture) ? null : scenario.fixture, startSetUp = !string.IsNullOrEmpty(options.StartState),
                    watch = options.Watch,
                };
                Session.runFolder = Path.Combine(RunJournal.Folder, "Runs", Session.runId);
                if (options.FixtureText != null)
                {
                    State = "fixture"; Notify();
                    QAPanel.Close();                                          // the fixture taps the game; the panel would cover it
                    string error = null;
                    yield return ApplyFixture(options, e => error = e);
                    if (error != null)
                    {
                        LastError = "fixture failed, so the session didn't start: " + error;
                        QALog.Warn(Module, LastError);
                        yield return RestoreSave(null);
                        Session = null; State = "idle"; Notify();
                        yield break;
                    }
                    Session.stateCaptured = true;
                }
                Engine = new ValidationEngine(plan, scenario, new LiveRuleContext(), QASpecs.Catalog);
                s_mark = QAProbes.Events.Mark();                              // fixture events are not the owner's play
            }
            else
            {
                Session = resume;
                Session.resumedCount++;
                Engine = new ValidationEngine(plan, scenario, new LiveRuleContext(), QASpecs.Catalog);
                Engine.Restore(resume.engine);
                s_mark = 0;                                                   // a new process: judge everything it captured
            }
            Session.selfTest = st.Checks;
            Session.specs = SpecStore.Describe(QAGameRules.AnyWatched(Session.watch)
                ? new[] { "tracking_plan", "unlock_flow", "iap_spec", "level_spec" }               // step 4b-e: the game rules' revision too
                : new[] { "tracking_plan", "unlock_flow", "iap_spec" });
            s_startedUtc = DateTime.Parse(Session.startedUtc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime();
            s_logStart = LogProbe.Count; s_eventStart = s_mark;
            Directory.CreateDirectory(Path.Combine(Session.runFolder, "screenshots"));
            // step 4b-d: only what is watched is judged; the plan's never-sent list too
            Engine.Watched = name => Watched(name);
            if (QAWatch.Watches(Session.watch, QAWatch.Unlocks)) QAUnlockMonitor.Begin(Session);   // WP-V4 checkpoints (keeps a resumed session's rows)
            else QAUnlockMonitor.Off();
            if (QAWatch.Watches(Session.watch, QAWatch.SavedProgress) && QAGame.Play != null) QALiveResume.Begin(Session); else QALiveResume.End();
            if (QAGameRules.AnyWatched(Session.watch)) QAGameRules.Begin(Session); else QAGameRules.End();   // step 4b-e
            QAKeepAwake.Begin();
            State = "running";
            SaveJournal();
            QALog.Info(Module, $"session {Session.runId} {(resume != null ? "resumed #" + Session.resumedCount : "started")} · {(scenario != null ? "scenario " + scenario.id : "free play")}{(Session.fixture != null ? " · fixture " + Session.fixture : "")} · {Engine.NextHint()}");
            if (options.Source == "panel") QAPanel.Close();                    // back to the game: the bar shows the verdicts
            QAValidatorHud.Show();
            Notify();
        }

        static IEnumerator ApplyFixture(ValStartOptions options, Action<string> error)
        {
            QAStateGuard.CaptureIfNeeded();
            foreach (var id in FixtureList.Split(options.FixtureText))
            {
                var sched = new QAScheduler(QAScheduler.WithTimeout(QAGame.Adapter.Fixtures.Apply(null, id), 60f, "fixture " + id));
                while (sched.Tick()) yield return null;
                if (sched.Error != null) { error(id + ": " + sched.Error.Message); QAUIInput.Uninstall(); yield break; }
                QALog.Info(Module, "fixture applied: " + id);
            }
            QAUIInput.Uninstall();                                            // the owner's touches only from here on
        }

        static IEnumerator RestoreSave(Action<string> result)
        {
            if (!QAStateGuard.HasSnapshot) { result?.Invoke(null); yield break; }
            string error = null;
            yield return QAStateGuard.RestoreIfAny(null, e => error = e);
            QAUIInput.Uninstall();
            result?.Invoke(error);
        }

        // ------------------------------------------------------------------ live
        /// Step 4b-d: watched in this session? Everything when no list; an event of the followed test case's steps always.
        internal static bool Watched(string eventName) =>
            Session?.watch == null || QAWatch.WatchesEvent(Session.watch, QASpecs.Tracking, eventName) ||
            (Engine?.Scenario?.steps.Any(st => st.expects.Any(x => EventNames.Matches(x.@event, eventName))) ?? false);

        static void Poll()
        {
            if (!Running) return;
            foreach (var e in QAProbes.Events.Since(s_mark))
            {
                s_mark = Math.Max(s_mark, e.Seq);
                var plantedValue = e.Params.TryGetValue(PlantedParam, out var pv) ? pv as string : null;
                var planted = plantedValue == LivePlant;
                if (plantedValue != null && !planted) continue;                // the self-test's own events
                if (!planted && !EventValidator.IsJudged(e, Engine.Catalog)) continue;
                if (!planted) QAGameRules.OnEvent(e, SessionTimeOf(e));       // step 4b-e: a rule may wait for any event, watched or not (one copy: the judged path)
                if (!planted && !Watched(e.Name))
                {
                    // step 4b-d: not watched this time: counted once in the report, not judged
                    Session.notWatched[e.Name] = (Session.notWatched.TryGetValue(e.Name, out var n) ? n : 0) + 1;
                    s_dirty = true; continue;
                }
                var row = Engine.Judge(e, SessionTimeOf(e), QAScreens.Current(), planted);
                if (row.verdict == EventValidator.NotTested)
                {
                    // WP-PICK: quiet; the developer log and Technical details still have it
                    QALog.Info(Module, $"#{row.seq} {row.@event} NOT TESTED{(planted ? " (PLANTED)" : "")} | {row.note}");
                    s_dirty = true; continue;
                }
                LastRow = row;
                var failed = row.checks.Where(c => c.verdict == "FAIL").ToList();
                QALog.Info(Module, $"#{row.seq} {row.@event} {row.verdict}{(planted ? " (PLANTED)" : "")}{(row.step != null ? " step " + row.step : "")}" +
                    (failed.Count > 0 ? ": " + string.Join("; ", failed.Select(c => c.ToString())) : "") +
                    (row.unexpected.Count > 0 ? " | not in the plan: " + string.Join(", ", row.unexpected) : "") + (row.note != null ? " | " + row.note : ""));
                if (row.verdict == "FAIL")
                {
                    LastFailAt = Time.realtimeSinceStartup;
                    var name = $"VAL_e{row.seq}_{Safe(row.@event)}{(Session.resumedCount > 0 ? "_r" + Session.resumedCount : "")}.png";
                    row.screenshot = "screenshots/" + name;
                    var captured = row;
                    QACapture.Request(Path.Combine(Session.runFolder, "screenshots", name), ok => { if (!ok) captured.screenshot = null; s_dirty = true; });
                    row.finding = Finding(row, failed);
                }
                s_dirty = true;
            }
            if (QAUnlockMonitor.Poll(Now)) s_dirty = true;
            if (QALiveResume.Poll(Now)) s_dirty = true;
            if (QAGameRules.Poll(Now)) s_dirty = true;
            if (s_dirty) { s_dirty = false; SaveJournal(); Notify(); }
        }

        static FindingRecord Finding(ValRow row, List<ValCheck> failed)
        {
            var first = failed.FirstOrDefault();
            var n = Engine.Rows.Count(r => r.finding != null && !r.planted) + 1;
            var f = new FindingRecord
            {
                id = row.planted ? $"PLANTED-{Session.runId}-{row.seq}" : $"NEW-{Session.runId}-{n}",
                title = $"{row.@event}: {string.Join(", ", failed.Select(c => c.param))} not as expected",
                result = "FAIL", fixture = Session.fixture,
                expected = first?.expected, source = first == null ? null : $"{first.source}{(first.row != null && (first.source == null || !first.source.Contains(first.row)) ? " · " + first.row : "")} · rule {first.rule}",
                actual = string.Join("; ", failed.Select(c => c.ToString())),
            };
            if (Session.fixture != null) f.preconditions.Add("fixture " + Session.fixture);
            if (Engine.Scenario != null) f.preconditions.Add($"scenario {Engine.Scenario.id}");
            foreach (var s in Session.screens.Skip(Math.Max(0, Session.screens.Count - 6))) f.repro.Add(s);
            f.repro.Add($"t={ValidationEngine.Num(row.t)} s: {row.@event} #{row.seq} captured on {row.screen ?? "?"}");
            if (row.screenshot != null) f.screenshots.Add(row.screenshot);
            f.eventSeq.Add(row.seq);
            return f;
        }

        public static void Signal(ValSignal kind, string screen = null)
        {
            if (!Running) return;
            var before = Engine.CurrentStep?.anchorT;
            Engine.Signal(kind, Now, screen);
            if (kind == ValSignal.Screen && screen != null)
            {
                Session.screens.Add($"t={ValidationEngine.Num(Now)} s: screen {screen}");
                if (Session.screens.Count > 40) Session.screens.RemoveAt(0);
            }
            if (Engine.CurrentStep?.anchorT != before) QALog.Info(Module, $"step {Engine.CurrentStep?.step} time taken: {Engine.CurrentStep?.anchorHow}");
            s_dirty = true;
        }

        /// The Next button: the current scenario step is done.
        public static void NextStep()
        {
            if (!Running || Engine.CurrentStep == null) { QALog.Info(Module, "next: no scenario step to close"); return; }
            var st = Engine.CurrentStep.step;
            Engine.NextStep(Now, "Next tapped");
            QALog.Info(Module, $"step {st} closed by Next · {Engine.NextHint()}");
            SaveJournal(); Notify();
        }

        /// qa.val.plant: a bad game_over (no context on an abandon) into the running session, to prove the live path.
        public static bool PlantLive()
        {
            if (!Running) { QALog.Info(Module, "plant: no session running"); return false; }
            if (PlantEvent == null) { QALog.Warn(Module, "plant: no plant path in this build"); return false; }
            var ok = PlantEvent("game_over", new Dictionary<string, object>
            {
                { "game_mode", "classic" }, { "ID", Guid.NewGuid().ToString() }, { "level_id", "1" }, { "time_spent", 3 },
                { "level_abandoned", 1 }, { "attempts", 1 }, { PlantedParam, LivePlant },
            });
            QALog.Info(Module, ok ? "planted a game_over without context (marked PLANTED, kept out of counts and result)" : "plant: the recorder isn't ready");
            return ok;
        }

        /// qa.val.plant.event (WP-PICK rare-path switch): an event of the game code's catalog, with the code's values, into
        /// the running session through the recorder only (never Firebase). Unpicked it must be NOT TESTED; picked, judged.
        public static bool PlantCatalogEvent(string name)
        {
            if (!Running) { QALog.Info(Module, "plant: no session running"); return false; }
            if (PlantEvent == null) { QALog.Warn(Module, "plant: no plant path in this build"); return false; }
            var c = QASpecs.Catalog?.Find(name);
            if (c == null) { QALog.Warn(Module, $"plant: '{name}' is not in this build's event catalog ({(QASpecs.Catalog == null ? "no catalog" : QASpecs.Catalog.events.Count + " events")})"); return false; }
            var ps = new Dictionary<string, object> { { PlantedParam, LivePlant } };
            foreach (var p in c.@params)
            {
                var v = p.values.Count > 0 ? p.values[0] : null;
                switch (p.type)
                {
                    case "long": ps[p.name] = long.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var l) ? l : 1L; break;
                    case "double": ps[p.name] = double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 1.0; break;
                    default: ps[p.name] = v ?? "qa"; break;
                }
            }
            var sent = EventNames.Concrete(c.name);
            var ok = PlantEvent(sent, ps);
            QALog.Info(Module, ok ? $"planted {sent} from the event catalog ({c.@params.Count} param(s), marked PLANTED, kept out of counts): {(QASpecs.Tracking?.Event(sent) == null ? "not picked, so it must be NOT TESTED" : QASpecs.Tracking.Event(sent).notTested ? "unticked, so it must be NOT TESTED" : "picked, so it is judged")}" : "plant: the recorder isn't ready");
            return ok;
        }

        // ------------------------------------------------------------------ stop
        public static void Stop(string reason, bool openReport = true)
        {
            if (!Running) { QALog.Info(Module, "stop: no session running" + (Active ? $" (it is {State})" : "")); return; }
            EnsureHost().StartCoroutine(StopRoutine(reason, openReport));
        }

        static IEnumerator StopRoutine(string reason, bool openReport)
        {
            Poll();                                                           // judge what is already captured
            State = "stopping"; Notify();
            Engine.Finish(Now);
            QAUnlockMonitor.Engine?.Finish(Now);
            QAGameRules.Finish(Now);                                          // step 4b-e: what is still waiting is judged as it is
            Session.stoppedReason = reason;
            SaveJournal();
            QALog.Info(Module, $"session {Session.runId} stopping ({reason}): {Engine.Counts()} · unlocks {UnlockCounts()}");
            while (QACapture.Pending > 0) yield return null;                  // FAIL screenshots on disk first

            var run = RunOf(Session, Result);
            QAUnlockMonitor.End();
            QALiveResume.End();
            QAGameRules.End();
            if (Session.stateCaptured)
            {
                string error = null;
                yield return RestoreSave(e => error = e);
                run.stateRestore = error == null ? "restored" : "FAILED: " + error;
            }
            string folder = null;
            try { folder = ReportWriter.Write(run, Session.runFolder, s_logStart, s_eventStart, new ValidationReport(Session, Engine)); }
            catch (Exception e) { QALog.Error(Module, "report writing failed: " + e); }
            TryDelete(JournalPath);
            ReportWriter.Prune(Path.Combine(RunJournal.Folder, "Runs"), 20);
            QAKeepAwake.End();
            LastReportFolder = folder;
            QALog.Info(Module, $"session {Session.runId} {run.result} · {Engine.Counts()} -> {folder}");
            State = "idle";
            Notify();
            if (openReport && folder != null) { QAPanel.Close(); QAResultsViewer.Open(folder); }
        }

        static RunRecord RunOf(ValSessionData s, string result)
        {
            var ended = DateTime.UtcNow;
            return new RunRecord
            {
                runId = s.runId, suite = "VAL", mode = "manual", source = s.source, startedUtc = s.startedUtc, endedUtc = ended.ToString("o"),
                durationSec = Math.Round((ended - DateTime.Parse(s.startedUtc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime()).TotalSeconds, 1),
                resumedCount = s.resumedCount, result = result, tiers = new[] { "T2" }, probes = s.selfTest ?? new List<ProbeRecord>(),
            };
        }

        static void WriteAborted(ValStartOptions options, ValSessionData resume, ValSelfTest st)
        {
            var s = resume ?? new ValSessionData { runId = NewRunId(), startedUtc = DateTime.UtcNow.ToString("o"), scenarioId = options.ScenarioId, source = options.Source, fixture = options.FixtureText };
            if (s.runFolder == null) s.runFolder = Path.Combine(RunJournal.Folder, "Runs", s.runId);
            s.selfTest = st?.Checks ?? new List<ProbeRecord>();
            s.specs = SpecStore.Describe(new[] { "tracking_plan", "unlock_flow", "iap_spec" });
            var run = RunOf(s, "ABORTED");
            run.abortReason = LastError;
            var engine = new ValidationEngine(QASpecs.Tracking, null, null, QASpecs.Catalog);
            if (resume != null) engine.Restore(resume.engine);
            try { LastReportFolder = ReportWriter.Write(run, s.runFolder, LogProbe.Count, QAProbes.Events.Mark(), new ValidationReport(s, engine)); }
            catch (Exception e) { QALog.Error(Module, "aborted report failed: " + e.Message); }
            if (resume != null) TryDelete(JournalPath);                       // a resume that can't prove its instruments ends here
        }

        // ------------------------------------------------------------------ journal and status
        static void SaveJournal()
        {
            if (Session == null) return;
            try
            {
                Session.engine = Engine?.Save() ?? Session.engine;
                if (QAUnlockMonitor.Engine != null) Session.unlocks = QAUnlockMonitor.Engine.Save();
                Directory.CreateDirectory(RunJournal.Folder);
                var tmp = JournalPath + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(Session, Formatting.Indented));
                if (File.Exists(JournalPath)) File.Delete(JournalPath);
                File.Move(tmp, JournalPath);
            }
            catch (Exception e) { QALog.Error(Module, "could not save the session journal: " + e.Message); }
        }

        public static string Status()
        {
            if (!Active)
                return "no session" + (LastError != null ? " · last start refused: " + LastError : "") + (LastReportFolder != null ? " · last report " + Path.GetFileName(LastReportFolder) : "") +
                       (HasPendingSession ? " · a session journal is waiting to resume" : "");
            if (Session == null || Engine == null) return State;
            var t = TimeSpan.FromSeconds(Now);
            return $"{State} {Session.runId} · {(int)t.TotalMinutes}:{t.Seconds:00} · {(Engine.Scenario != null ? "scenario " + Engine.Scenario.id : "free play")} · {Engine.Rows.Count(r => !r.planted)} event(s) · {Engine.Counts()} · unlocks {UnlockCounts()}{(QAGameRules.On ? " · game rules " + RuleCounts() : "")} · {Engine.NextHint()}";
        }

        /// The game rules' counts in one line (step 4b-e).
        public static string RuleCounts()
        {
            var c = GameRulesEngine.Count(Session?.rules);
            return $"PASS {c.pass} · FAIL {c.fail} · NOT SEEN {c.notSeen} · SKIPPED {c.skipped}";
        }

        /// The unlock checkpoints' counts in one line (WP-V4).
        public static string UnlockCounts()
        {
            var e = QAUnlockMonitor.Engine;
            if (e == null) return "off";
            var c = e.Counts();
            return $"PASS {c.pass} · FAIL {c.fail} · PENDING {c.pending} · SKIPPED {c.skipped} · NOT SEEN {c.notSeen}";
        }

        static string NewRunId() => $"{DateTime.Now:yyyyMMdd-HHmmss}_val_{Application.version}";
        static string Safe(string s) => new string((s ?? "event").Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_').ToArray());
        static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch (Exception e) { QALog.Warn(Module, "delete failed: " + e.Message); } }

        // ------------------------------------------------------------------ host
        sealed class Host : MonoBehaviour
        {
            string _screen;
            float _nextScreenPoll;

            void Update()
            {
                if (!Running) return;
                Poll();
                if (Time.realtimeSinceStartup >= _nextScreenPoll)
                {
                    _nextScreenPoll = Time.realtimeSinceStartup + 0.25f;
                    var now = QAScreens.Current();
                    if (now != _screen) { _screen = now; Signal(ValSignal.Screen, now); }
                }
            }

            void OnApplicationFocus(bool focus) { if (Running) { Signal(focus ? ValSignal.Focus : ValSignal.Unfocus); if (!focus) { Poll(); SaveJournal(); } } }
            void OnApplicationPause(bool paused) { if (Running && paused) { Poll(); SaveJournal(); } }
        }
    }
}
