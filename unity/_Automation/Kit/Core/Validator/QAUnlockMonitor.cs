using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace QA.Automation
{
    /// Finds the unlock checkpoints of a running validation session (SIGNATURE_INDEX section 3.6, RULES R15.8):
    /// the gameplay screen appears (gameplay.enter), the code's level changes (level.change), another screen comes on
    /// top (screen.change). It waits for the screen to settle, then asks UnlockCheckpoints for the rows. Driven by
    /// QAValidator's host every frame; passive (R15.5): it only reads the game through the adapter's probe.
    public static class QAUnlockMonitor
    {
        const string Module = "unlock";
        public const float SettleSec = 0.8f;
        const float PollSec = 0.25f;

        /// Set by the adapter bootstrap (DinoUnlockProbe for DinoDoku).
        public static IUnlockProbe Probe;
        public static UnlockCheckpoints Engine { get; private set; }
        public static ValUnlockRow LastRow { get; private set; }

        sealed class Due { public string kind, screen; public float at; }
        static readonly List<Due> s_queue = new List<Due>();
        static bool s_gameplay; static int s_level = int.MinValue; static string s_screen;
        static int s_entryLevel = -1;                                         // the level of the current gameplay entry
        static float s_nextPoll;
        static bool s_changed;                                               // a plant between polls: save the journal
        static ValSessionData s_session;

        /// A new session, or a resumed one (the journal's rows are kept).
        internal static void Begin(ValSessionData session)
        {
            s_session = session;
            if (session.unlocks == null) session.unlocks = new UnlockEngineState();
            Engine = new UnlockCheckpoints(QASpecs.Unlocks, Probe);
            Engine.Restore(session.unlocks);
            s_queue.Clear(); LastRow = session.unlocks.rows.LastOrDefault();
            s_gameplay = false; s_entryLevel = -1;                            // gameplay already open counts as an entry
            s_level = Probe != null ? Probe.Level : int.MinValue;
            s_screen = QAScreens.Current();
            QALog.Info(Module, Probe == null ? "no unlock probe in this build: unlock checkpoints are off" :
                $"checkpoints on · unlock_flow {SpecStore.Origin("unlock_flow")} · level {s_level} · {Probe.Features.Count} features: {string.Join(", ", Probe.Features)}");
        }

        internal static void End() { s_session = null; s_queue.Clear(); }
        /// Step 4b-d: a session that does not watch Feature unlocks has no checkpoints (and no rows from an earlier session).
        internal static void Off() { s_session = null; s_queue.Clear(); Engine = null; LastRow = null; }

        /// unlock_flow saved during the session (WP-V3): the next checkpoints use it.
        internal static void OnSpecSaved()
        {
            if (Engine == null) return;
            Engine.UseSpec(QASpecs.Unlocks);
            QALog.Info(Module, $"unlock_flow {SpecStore.Origin("unlock_flow")} applies from the next checkpoint");
        }

        /// Called every frame while a session runs. True when rows were added or settled (the journal is saved then).
        internal static bool Poll(double now)
        {
            if (Probe == null || Engine == null || s_session == null) return false;
            var changed = s_changed; s_changed = false;
            var rt = Time.realtimeSinceStartup;
            if (rt >= s_nextPoll)
            {
                s_nextPoll = rt + PollSec;
                int level; bool gameplay; string screen;
                try { level = Probe.Level; gameplay = Probe.GameplayShown; screen = QAScreens.Current(); }
                catch (Exception e) { QALog.Warn(Module, "probe read failed: " + e.Message); return false; }
                if (level >= 0 && s_level != int.MinValue && s_level >= 0 && level != s_level)
                    Queue("level.change", screen, 0f, $"level {s_level} -> {level}");
                if (level >= 0) s_level = level;
                if (gameplay && !s_gameplay) { s_entryLevel = level; Queue("gameplay.enter", screen, SettleSec, $"the gameplay screen appeared (level {level})"); }
                s_gameplay = gameplay;
                if (screen != s_screen)
                {
                    var entering = s_queue.Any(d => d.kind == "gameplay.enter");
                    if (!(entering && screen == "screen.gameplay")) Queue("screen.change", screen, SettleSec, $"{s_screen ?? "(none)"} -> {screen ?? "(none)"}");
                    s_screen = screen;
                }

                foreach (var r in Engine.Tick(now)) { Handle(r, "settled"); changed = true; }
            }

            for (var i = 0; i < s_queue.Count; i++)
            {
                var d = s_queue[i];
                if (rt < d.at) continue;
                s_queue.RemoveAt(i--);
                if (d.kind == "screen.change" && QAScreens.Current() != d.screen) continue;       // it didn't stay: transient
                if (d.kind == "gameplay.enter" && !SafeGameplay()) continue;
                // gameplay features belong to the level that was entered; after a win (the level already raised) they
                // wait for the next entry: the win animation hides the guide on purpose
                var inGameplay = SafeGameplay();
                if (d.kind == "screen.change" && d.screen == "screen.gameplay" && inGameplay && SafeLevel() != s_entryLevel)
                {
                    QALog.Info(Module, $"back on gameplay after level {s_entryLevel} ended (level now {SafeLevel()}): nothing to judge until the next entry");
                    continue;
                }
                var level = d.kind != "level.change" && inGameplay && s_entryLevel >= 0 ? s_entryLevel : SafeLevel();
                var rows = Engine.Checkpoint(d.kind, now, Math.Max(-1, level), QAScreens.Current());
                foreach (var r in rows) Handle(r, null);
                if (rows.Count > 0) changed = true;
            }
            return changed;
        }

        static void Queue(string kind, string screen, float delay, string why)
        {
            s_queue.RemoveAll(d => d.kind == kind && kind != "level.change");                   // the newest wins
            s_queue.Add(new Due { kind = kind, screen = screen, at = Time.realtimeSinceStartup + delay });
            QALog.Info(Module, $"checkpoint {kind}: {why}{(delay > 0 ? $" (read in {QALog.Num(delay)} s, when the screen has settled)" : "")}");
        }

        static int SafeLevel() { try { return Probe.Level; } catch { return -1; } }
        static bool SafeGameplay() { try { return Probe.GameplayShown; } catch { return false; } }

        static void Handle(ValUnlockRow r, string how)
        {
            LastRow = r;
            QALog.Info(Module, $"u{r.id} {r}{(how != null ? " [" + how + "]" : "")}{(r.planted ? " (PLANTED)" : "")} | code: {r.codeHow} | screen: {r.screenHow}");
            if (r.verdict != "FAIL" || s_session == null) return;
            QAValidator.MarkFail();
            var name = $"VAL_u{r.id}_{Safe(r.feature)}{(s_session.resumedCount > 0 ? "_r" + s_session.resumedCount : "")}.png";
            r.screenshot = "screenshots/" + name;
            var captured = r;
            QACapture.Request(Path.Combine(s_session.runFolder, "screenshots", name), ok => { if (!ok) captured.screenshot = null; });
            r.finding = Finding(r);
        }

        static FindingRecord Finding(ValUnlockRow r)
        {
            var n = Engine.Rows.Count(x => x.finding != null && !x.planted) + 1;
            var f = new FindingRecord
            {
                id = r.planted ? $"PLANTED-{s_session.runId}-u{r.id}" : $"NEW-{s_session.runId}-u{n}",
                title = $"{r.feature} at level {r.level}: expected {r.expected}, code {r.code}, screen {r.screen ?? "n/a"}",
                result = "FAIL", fixture = s_session.fixture, expected = r.expected,
                source = $"{r.source}{(r.row != null ? " · " + r.row : "")} (unlock_flow r{r.revision})",
                actual = $"code: {r.code} ({r.codeHow}); screen: {r.screen ?? "n/a"} ({r.screenHow})",
            };
            if (s_session.fixture != null) f.preconditions.Add("fixture " + s_session.fixture);
            foreach (var s in s_session.screens.Skip(Math.Max(0, s_session.screens.Count - 6))) f.repro.Add(s);
            f.repro.Add($"t={ValidationEngine.Num(r.t)} s: checkpoint {r.checkpoint} at level {r.level}: {r.detail}");
            if (r.screenshot != null) f.screenshots.Add(r.screenshot);
            return f;
        }

        /// qa.val.unlock.plant: a checkpoint whose screen fact is flipped. Must come out FAIL (RULES R8.2).
        public static bool PlantLive()
        {
            if (!QAValidator.Running || Engine == null) { QALog.Info(Module, "plant: no session running"); return false; }
            if (Probe == null) { QALog.Warn(Module, "plant: no unlock probe in this build"); return false; }
            var feature = Probe.Features.FirstOrDefault(f => Engine.Spec?.unlocks.Any(u => u.feature == f) == true) ?? Probe.Features.FirstOrDefault();
            if (feature == null) { QALog.Warn(Module, "plant: the probe reads no feature"); return false; }
            var r = Engine.Plant(QAValidator.Now, SafeLevel(), feature);
            if (r == null) return false;
            Handle(r, "planted"); s_changed = true;
            QALog.Info(Module, $"planted {feature}: judged {r.verdict} (must be FAIL; marked PLANTED, kept out of counts and result)");
            return r.verdict == "FAIL";
        }

        /// qa.unlock.now: every feature as the probe reads it now, with the verdict it would get. Nothing is recorded.
        public static List<string> Now()
        {
            if (Probe == null) return new List<string> { "no unlock probe in this build" };
            var spec = QASpecs.Unlocks;
            var level = SafeLevel();
            var probe = new UnlockCheckpoints(spec, Probe);
            var lines = new List<string> { $"level {level} · screen {QAScreens.Current()} · gameplay {(SafeGameplay() ? "shown" : "not shown")} · unlock_flow {SpecStore.Origin("unlock_flow")}" };
            foreach (var kind in new[] { "gameplay.enter", "level.change", "screen.change" })
                foreach (var r in probe.Checkpoint(kind, 0, level, QAScreens.Current()))
                    lines.Add($"{r.feature}: expected {r.expected} · code {r.code} ({r.codeHow}) · screen {r.screen ?? "n/a"} ({r.screenHow}) -> {r.verdict}{(r.detail != null ? " (" + r.detail + ")" : "")}");
            return lines;                                                     // one log line each: logcat cuts long messages
        }

        /// Part of the Validator's instrument self-test (RULES R15.11): spec, probe, and a judge control.
        public static List<ProbeRecord> SelfTest()
        {
            var list = new List<ProbeRecord>();
            var spec = QASpecs.Unlocks;
            list.Add(new ProbeRecord { name = "unlock spec", selfTest = spec != null && spec.unlocks.Count > 0 ? "PASS" : "FAIL",
                detail = spec == null ? "no unlock_flow in this build or on this device" : $"unlock_flow {SpecStore.Origin("unlock_flow")}: {spec.unlocks.Count} unlocks" });
            if (Probe == null) list.Add(new ProbeRecord { name = "unlock probe", selfTest = "FAIL", detail = "the game adapter gives no unlock probe (QAUnlockMonitor.Probe)" });
            else
            {
                string detail; var ok = true;
                try
                {
                    var level = Probe.Level;
                    var unbound = spec == null ? new List<string>() : spec.unlocks.Select(u => u.feature).Where(f => !Probe.Features.Contains(f)).ToList();
                    ok = level >= 0;
                    detail = ok ? $"reads level {level} and {Probe.Features.Count} features" + (unbound.Count > 0 ? $"; not read in this game: {string.Join(", ", unbound)} (listed as NOT SEEN)" : "")
                                : "the probe can't read the level yet (the save isn't loaded?)";
                }
                catch (Exception e) { ok = false; detail = "the probe failed: " + e.Message; }
                list.Add(new ProbeRecord { name = "unlock probe", selfTest = ok ? "PASS" : "FAIL", detail = detail });
            }
            // judge control: code usable, screen locked must be FAIL; the label disagreeing must be FAIL too
            var (v1, _) = UnlockJudge.Judge("usable", "usable", "locked", null, false);
            var (v2, _) = UnlockJudge.Judge("LEVEL 3", "LEVEL 4", "LEVEL 4", null, false);
            var (v3, _) = UnlockJudge.Judge("locked", "locked", "locked", null, false);
            var judged = v1 == "FAIL" && v2 == "FAIL" && v3 == "PASS";
            list.Add(new ProbeRecord { name = "unlock judge", selfTest = judged ? "PASS" : "FAIL",
                detail = $"planted code usable / screen locked -> {v1}; planted label LEVEL 3 vs LEVEL 4 -> {v2}; agreeing lock -> {v3}" });
            return list;
        }

        static string Safe(string s) => new string((s ?? "unlock").Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_').ToArray());
    }
}
