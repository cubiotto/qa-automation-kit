using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IngameDebugConsole;
using UnityEngine;

namespace QA.Automation
{
    /// Debug-console commands (RULES R9.2). The console is enabled in CHEAT builds. 'qa.open' is also the fallback
    /// when the cheat-panel entry can't be injected (R1.2). Every answer is a "[QA][console]" log line, so it shows
    /// in the console and in logcat.
    public static class QAConsole
    {
        const string Module = "console";
        static bool s_registered;

        /// The adapter's read-only save summary for 'qa.save' (never the encrypted blobs or keys, RULES R11).
        public static Func<string> SaveProvider;

        static void SpecCmd(string spec, Func<SpecEdit, string> action)
        {
            try { QALog.Info(Module, "spec " + action(SpecEdit.Open(spec))); }
            catch (ArgumentException e) { QALog.Info(Module, "spec: " + e.Message); }
        }

        public static void Register()
        {
            if (s_registered) return;
            s_registered = true;
            DebugLogConsole.AddCommand("qa.open", "QA: open the QA Automation panel", () => QAPanel.Open());
            DebugLogConsole.AddCommand("qa.status", "QA: hook, probe and runner status", Status);
            DebugLogConsole.AddCommand("qa.screen", "QA: the screen currently on top", () => QALog.Info(Module, "screen: " + (QAGame.Adapter != null ? QAGame.Adapter.Screens.Describe() : QAScreens.Current())));
            DebugLogConsole.AddCommand("qa.spec", "QA: expected-result specs in use (origin, revision, counts)", () => QALog.Info(Module, "specs: " + QASpecs.Describe()));
            DebugLogConsole.AddCommand<string>("qa.spec.reset", "QA: drop this device's copy of a spec (the baked one applies again)", name => { SpecStore.ResetToBaked(name); SpecEdit.Forget(name); });
            // WP-V3: the expectation editor from the console (the same checks as the Specs tab)
            DebugLogConsole.AddCommand<string, string>("qa.spec.get", "QA: read a spec value, e.g. qa.spec.get tracking_plan events[game_over].params[context].rule", (s, p) => SpecCmd(s, e => "get " + p + " = " + e.Get(p)));
            DebugLogConsole.AddCommand<string, string, string>("qa.spec.set", "QA: change a spec value (checked like the Specs tab; saved only by qa.spec.save)", (s, p, v) => SpecCmd(s, e => { var err = e.Set(p, v); return err == null ? $"set {p} = {v} (unsaved; qa.spec.save {s})" : $"refused {p} = {v}: {err}"; }));
            DebugLogConsole.AddCommand<string>("qa.spec.save", "QA: save the edited spec on this device (revision + 1)", s => SpecCmd(s, e => { var r = e.Save("owner on " + SystemInfo.deviceModel + " (console)", out var err); return err ?? $"saved {s} r{r}"; }));
            DebugLogConsole.AddCommand<string>("qa.spec.check", "QA: every problem in the edited spec", s => SpecCmd(s, e => { var p = e.ValidateAll(); return p.Count == 0 ? $"check {s}: no problems{(e.Dirty ? " (unsaved changes)" : "")}" : $"check {s}: {p.Count} problem(s): {string.Join(" | ", p.Take(5))}"; }));
            DebugLogConsole.AddCommand<string>("qa.spec.discard", "QA: drop the unsaved changes of a spec", s => SpecCmd(s, e => { e.Discard(); return $"discarded: {s} is {SpecStore.Origin(s)}"; }));
            DebugLogConsole.AddCommand("qa.judge", "QA: judge the last 10 captured tracking events against tracking_plan", () => Judge(10));
            DebugLogConsole.AddCommand<int>("qa.judge", "QA: judge the last n captured tracking events against tracking_plan", Judge);
            DebugLogConsole.AddCommand("qa.state", "QA: the game adapter's state snapshot", () => QALog.Info(Module, "state: " + (QAGame.Adapter != null ? QAGame.Adapter.Driver.Snapshot().ToString() : "no game adapter")));
            DebugLogConsole.AddCommand("qa.events", "QA: last 20 captured tracking events", () => Events(20));
            DebugLogConsole.AddCommand<int>("qa.events", "QA: last n captured tracking events", Events);
            DebugLogConsole.AddCommand("qa.ads", "QA: last 20 captured ad events", () => Ads(20));
            DebugLogConsole.AddCommand<int>("qa.ads", "QA: last n captured ad events", Ads);
            DebugLogConsole.AddCommand("qa.save", "QA: the game's saved progress (read-only summary)", Save);
            DebugLogConsole.AddCommand<string>("qa.run", "QA: run a suite unattended (T1), e.g. qa.run SELF", suite => Run(suite, "unattended"));
            DebugLogConsole.AddCommand<string, string>("qa.run", "QA: run a suite in a mode: unattended | assisted | trace", Run);
            DebugLogConsole.AddCommand<string>("qa.runall", "QA: run a suite with all tiers (T1, T2, T3), assisted", suite => QARunner.Ensure().StartRun(RunRequest.For(suite, RunMode.Assisted, true, "console")));
            DebugLogConsole.AddCommand("qa.stop", "QA: stop the current run", () => { if (QARunner.Instance == null || QARunner.Instance.State == RunState.Idle) QALog.Info(Module, "no run to stop"); else QARunner.Instance.Stop("qa.stop"); });
            DebugLogConsole.AddCommand("qa.ok", "QA: confirm the pending human step (T2)", QAAssist.Confirm);
            DebugLogConsole.AddCommand("qa.skip", "QA: skip the pending human step (T2 test becomes SKIPPED)", QAAssist.Decline);
            DebugLogConsole.AddCommand("qa.suites", "QA: list the test suites in this build", Suites);
            DebugLogConsole.AddCommand("qa.last", "QA: result and folder of the last run", Last);
            DebugLogConsole.AddCommand("qa.runs", "QA: the runs stored on this device", Runs);
            DebugLogConsole.AddCommand("qa.view", "QA: open the report of the newest run", () => View(null));
            DebugLogConsole.AddCommand<string>("qa.view", "QA: open the report of a run (runId or its start, e.g. 20260928-2301)", View);
            // WP-V2: the Live Validator (RULES R15.11 debug path)
            DebugLogConsole.AddCommand("qa.validate", "QA: Live Validator status", () => QALog.Info(Module, "validate: " + QAValidator.Status()));
            DebugLogConsole.AddCommand<string>("qa.validate", "QA: Live Validator: start (free play) | stop | status", cmd => Validate(cmd, null));
            DebugLogConsole.AddCommand<string, string>("qa.validate", "QA: Live Validator: start <scenarioId> (see qa.val.scenarios)", Validate);
            DebugLogConsole.AddCommand("qa.val.rows", "QA: the last 10 judged events of the session", () => ValRows(10));
            DebugLogConsole.AddCommand<int>("qa.val.rows", "QA: the last n judged events of the session", ValRows);
            DebugLogConsole.AddCommand("qa.val.next", "QA: close the current scenario step (the Next button)", QAValidator.NextStep);
            DebugLogConsole.AddCommand("qa.val.selftest", "QA: run the Validator's instrument self-test only", QAValidator.RunSelfTestOnly);
            DebugLogConsole.AddCommand("qa.val.scenarios", "QA: the scenarios in tracking_plan", ValScenarios);
            DebugLogConsole.AddCommand("qa.val.plant", "QA: plant a bad game_over into the running session (marked PLANTED, not counted)", () => QAValidator.PlantLive());
            DebugLogConsole.AddCommand<string>("qa.val.plant.event", "QA: plant an event of the game code's catalog, with the code's values (marked PLANTED, not counted): NOT TESTED unless picked", n => QAValidator.PlantCatalogEvent(n));
            // step 4b-d: what a Live Check watches (the remembered choice the panel shows): qa.watch, qa.watch all, qa.watch Boosters|Saved progress
            DebugLogConsole.AddCommand("qa.watch", "QA: the topics a Live Check watches, and the topics there are", () => QALog.Info(Module, $"watch: {QAWatch.Words(QAWatch.Load())} | topics: {string.Join(" | ", QAWatch.Topics().Select(x => x.id + (x.builtin ? "" : " (" + x.about + ")")))}"));
            DebugLogConsole.AddCommand<string>("qa.watch", "QA: watch these topics next Live Check: all, or topic names separated by |", w => { QAWatch.Save(w == "all" ? null : w.Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToList()); QALog.Info(Module, "watch set: " + QAWatch.Words(QAWatch.Load())); });
            DebugLogConsole.AddCommand("qa.catalog", "QA: the events the game code sends (this build's event catalog) and which are tested", Catalog);
            // WP-V4: unlock checkpoints (RULES R15.8)
            DebugLogConsole.AddCommand("qa.val.unlocks", "QA: the last 10 unlock checkpoint rows of the session", () => UnlockRows(10));
            DebugLogConsole.AddCommand<int>("qa.val.unlocks", "QA: the last n unlock checkpoint rows of the session", UnlockRows);
            DebugLogConsole.AddCommand("qa.unlock.now", "QA: every unlock feature as the probe reads it now (expected, code, screen, verdict); records nothing", () => { foreach (var line in QAUnlockMonitor.Now()) QALog.Info("unlock", "now: " + line); });
            DebugLogConsole.AddCommand("qa.val.unlock.plant", "QA: plant an unlock checkpoint whose screen fact is flipped (must be FAIL; marked PLANTED, not counted)", () => QAUnlockMonitor.PlantLive());
            // WP-AUTO step 4b-e: game rules
            DebugLogConsole.AddCommand("qa.rules.now", "QA: every game rule feature read now: on screen, in the save, stored (and its event); records nothing", () => { foreach (var line in QAGameRules.Now()) QALog.Info("rules", "now: " + line); });
            DebugLogConsole.AddCommand("qa.rules", "QA: the game rule rows of the running Live Check (last 10)", () => { foreach (var r in (QAValidator.Session?.rules ?? new List<ValRuleRow>()).Skip(Math.Max(0, (QAValidator.Session?.rules.Count ?? 0) - 10))) QALog.Info("rules", $"#{r.id} {r.rule} {r.verdict}{(r.planted ? " (PLANTED)" : "")}: {r.says}"); });
            DebugLogConsole.AddCommand("qa.rules.plant", "QA: the next game rule judged gets a reading off by one (must be FAIL; marked PLANTED, not counted)", () => QAGameRules.Plant());
            QALog.Info(Module, "commands registered: qa.open qa.status qa.screen qa.events [n] qa.ads [n] qa.save qa.run <suite> [mode] qa.runall qa.stop qa.ok qa.skip qa.suites qa.last qa.runs qa.view [runId] qa.validate start|stop|status [scenario] qa.val.rows [n] qa.val.next qa.val.selftest qa.val.scenarios qa.val.plant qa.val.plant.event <name> qa.catalog qa.spec qa.spec.get|set|save|check|discard|reset");
        }

        static void Validate(string cmd, string scenario)
        {
            switch ((cmd ?? "status").ToLowerInvariant())
            {
                case "start":
                    var why = QAValidator.Start(new ValStartOptions { ScenarioId = string.IsNullOrEmpty(scenario) ? null : scenario, Source = "console", Watch = QAWatch.Load() });   // step 4b-d: the remembered watch list
                    QALog.Info(Module, why == null ? $"validate: starting ({scenario ?? "free play"}): self-test first" : "validate: refused: " + why);
                    break;
                case "stop": QAValidator.Stop("qa.validate stop"); break;
                case "status": QALog.Info(Module, "validate: " + QAValidator.Status()); break;
                default: QALog.Warn(Module, $"validate: unknown '{cmd}': use start [scenarioId], stop or status"); break;
            }
        }

        static void ValRows(int n)
        {
            var e = QAValidator.Engine;
            if (e == null || e.Rows.Count == 0) { QALog.Info(Module, "val: no judged events" + (QAValidator.Active ? "" : " (no session)")); return; }
            foreach (var r in e.Rows.Skip(Math.Max(0, e.Rows.Count - Math.Max(1, n))))
                QALog.Info(Module, $"val #{r.seq} t={ValidationEngine.Num(r.t)} {r.@event} {r.verdict}{(r.planted ? " PLANTED" : "")}{(r.step != null ? " step " + r.step : "")} | " +
                                   string.Join("; ", r.checks.Where(k => k.verdict != "PASS").Select(k => k.ToString())) + (r.unexpected.Count > 0 ? " | unexpected " + string.Join(",", r.unexpected) : ""));
            QALog.Info(Module, "val counts: " + e.Counts() + " | " + e.NextHint());
        }

        /// WP-V4: the session's unlock checkpoint rows, with the three states.
        static void UnlockRows(int n)
        {
            var e = QAUnlockMonitor.Engine;
            if (e == null || e.Rows.Count == 0) { QALog.Info("unlock", "no unlock checkpoint yet" + (QAValidator.Active ? "" : " (no session)")); return; }
            foreach (var r in e.Rows.Skip(Math.Max(0, e.Rows.Count - Math.Max(1, n))))
                QALog.Info("unlock", $"u{r.id} t={ValidationEngine.Num(r.t)} {r}{(r.planted ? " PLANTED" : "")} | code: {r.codeHow} | screen: {r.screenHow}");
            QALog.Info("unlock", "unlock counts: " + QAValidator.UnlockCounts());
        }

        /// WP-PICK: the build's event catalog, one line per event, with whether the expected results test it.
        static void Catalog()
        {
            var c = QASpecs.Catalog; var plan = QASpecs.Tracking;
            if (c == null) { QALog.Info(Module, "catalog: none in this build (run the code checks, then make a test build)"); return; }
            QALog.Info(Module, $"catalog: {c.events.Count} events in the game code (commit {c.gameCommit}): " +
                               string.Join(", ", c.events.GroupBy(e => e.status).Select(g => $"{g.Key} {g.Count()}")) + $" | values from the code to check: {plan?.ToCheck().Count ?? 0}");
            foreach (var e in c.events)
            {
                var spec = plan?.events.FirstOrDefault(x => x.name == e.name);
                var tested = spec == null ? "not picked" : spec.notTested ? "unticked" : "tested";
                QALog.Info(Module, $"catalog {e.name}: {tested} · {e.status} · {e.destination} · {e.@params.Count} param(s){(e.why != null ? " · " + e.why : "")}");
            }
        }

        static void ValScenarios()
        {
            var plan = QASpecs.Tracking;
            if (plan == null) { QALog.Info(Module, "val: no tracking_plan"); return; }
            foreach (var s in plan.scenarios) QALog.Info(Module, $"scenario {s.id} ({s.steps.Count} steps, needs {s.fixture}): {string.Join(" -> ", s.steps.Select(x => x.step + " " + x.action))}");
        }

        public static void Run(string suite, string mode)
        {
            if (!Enum.TryParse<RunMode>(mode ?? "unattended", true, out var m)) { QALog.Warn(Module, $"unknown mode '{mode}': use unattended, assisted or trace"); return; }
            QARunner.Ensure().StartRun(RunRequest.For(suite, m, false, "console"));
        }

        static void Status()
        {
            var r = QARunner.Instance;
            var run = r?.Current;
            var runner = r == null ? "none" : r.State == RunState.Idle ? "Idle" : $"{r.State} {run?.suite} {run?.tests.Count}/{r.PlannedCount} test {r.CurrentTest?.Id} ({ResultNames.Of(r.CurrentMode)})";
            QALog.Info(Module, $"{QAProbes.Summary()} | runner {runner} | panel entry {(QACheatPanelEntry.Injected ? "at " + QACheatPanelEntry.Where : "missing: " + QACheatPanelEntry.LastError)}");
            QALog.Info(Module, $"screen {QAScreens.Current()} | sleep {QAKeepAwake.Describe(Screen.sleepTimeout)}{(QAKeepAwake.Active ? " (kept awake by the run, restores " + QAKeepAwake.Describe(QAKeepAwake.Saved) + ")" : "")} | HUD {(QAHud.Visible ? "shown" : "hidden")} | prompt {(QAAssist.PendingTest ?? "none")} | panel {(QAPanel.IsOpen ? "open" : "closed")} | viewer {QAResultsViewer.OpenFolder ?? "closed"}");
        }

        static void Events(int n)
        {
            foreach (var e in QAProbes.Events.Last(Math.Max(1, n))) QALog.Info(Module, $"#{e.Seq} [{e.Agent}] {e.Name} {e.ParamsText()}");
            if (QAProbes.Events.Count == 0) QALog.Info(Module, "no events captured yet");
        }

        static void Ads(int n)
        {
            foreach (var a in QAProbes.Ads.Last(Math.Max(1, n))) QALog.Info(Module, $"#{a.Seq} {a}");
            if (QAProbes.Ads.Count == 0) QALog.Info(Module, "no ad events captured yet");
        }

        /// Debug path for WP-V1 (before the Validator overlay): each judged event with its failed checks.
        public static void Judge(int n)
        {
            var plan = QASpecs.Tracking;
            if (plan == null) { QALog.Info(Module, "judge: no tracking_plan in this build or on this device"); return; }
            var ctx = new LiveRuleContext();
            var events = QAProbes.Events.Last(2000).Where(e => EventValidator.IsJudged(e, QASpecs.Catalog)).ToList();
            if (events.Count == 0) { QALog.Info(Module, "judge: no game events captured yet"); return; }
            foreach (var e in events.Skip(Math.Max(0, events.Count - Math.Max(1, n))))
                QALog.Info(Module, "judge " + EventValidator.Validate(e, plan, ctx, QASpecs.Catalog));
        }

        static void Save()
        {
            if (SaveProvider == null) { QALog.Info(Module, "save: no game adapter"); return; }
            try { QALog.Info(Module, "save: " + (SaveProvider() ?? "save data not loaded yet")); }
            catch (Exception e) { QALog.Warn(Module, "save provider failed: " + e.Message); }
        }

        static void Suites()
        {
            foreach (var s in TestRegistry.Suites())
            {
                var mine = TestRegistry.Discover().Where(d => d.Suite == s).ToList();
                QALog.Info(Module, $"{s}: {mine.Count} test(s), T1 {mine.Count(d => d.Tier == Tier.T1)} / T2 {mine.Count(d => d.Tier == Tier.T2)} / T3 {mine.Count(d => d.Tier == Tier.T3)}, controls {mine.Count(d => d.ExpectedResult != null)}");
            }
        }

        static void Last()
        {
            var r = QARunner.Instance;
            QALog.Info(Module, r?.LastRun == null ? "no run finished in this session (qa.runs lists stored runs)" : $"{r.LastRun.runId} {r.LastRun.result} -> {r.LastRunFolder}");
        }

        static string[] RunFolders()
        {
            var root = Path.Combine(RunJournal.Folder, "Runs");
            return Directory.Exists(root) ? Directory.GetDirectories(root).OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToArray() : new string[0];
        }

        static void Runs()
        {
            var dirs = RunFolders();
            if (dirs.Length == 0) { QALog.Info(Module, "no runs stored"); return; }
            foreach (var d in dirs) { var i = RunInfo.Read(d); QALog.Info(Module, $"{Path.GetFileName(d)} {i.Result} {i.Line}"); }
        }

        static void View(string runId)
        {
            var dir = RunFolders().FirstOrDefault(d => runId == null || Path.GetFileName(d).StartsWith(runId, StringComparison.OrdinalIgnoreCase));
            if (dir == null) { QALog.Info(Module, runId == null ? "no runs stored" : "no run starts with " + runId); return; }
            QAPanel.Close();
            QAResultsViewer.Open(dir);
        }
    }
}
