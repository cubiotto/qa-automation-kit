using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace QA.Automation
{
    // WP-AUTO step 4b-e (SIGNATURE_INDEX section 22): Game rules while you play, a Live Check topic. Every 0.25 s it takes
    // the buttons pressed and one look at the game (IGameReadings, from the adapter) and gives them to GameRulesEngine;
    // every tracking event too (watched or not: a rule may wait for it). The rules are the expected results' Game_rules tab
    // (level_spec, D-058), never the game. A FAIL gets a screenshot and turns the session red, like a tracking check.

    internal static class QAGameRules
    {
        const string Module = "rules";
        public const float LookEverySec = 0.1f;   // 0.25 s before the 2026-10-22 fix: two reveals half a second apart were read as one

        public static GameRulesEngine Engine { get; private set; }
        static ValSessionData s_session;
        static float s_next;
        static bool s_warned;

        internal static bool On => Engine != null;

        static GameRulesEngine New(IEnumerable<GameRule> rules, IGameReadings g) =>
            new GameRulesEngine(rules, g.Features, g.Happenings, QARunSettings.StepEventSec, f => { try { return g.Stored(f); } catch (Exception) { return null; } });

        internal static void Begin(ValSessionData session)
        {
            var g = QAGame.Readings;
            if (g == null) { QALog.Info(Module, "Game rules: this game gives no readings, nothing is judged"); return; }
            s_session = session; s_warned = false;
            Engine = New(Watched(session.watch), g);                         // step 4b-f: the rules of the watched topics only
            Engine.Rows.AddRange(session.rules);                             // a resumed session keeps its rows
            foreach (var p in Engine.Problems) QALog.Warn(Module, "not judged: " + p);
            QALog.Info(Module, $"Game rules are watched: {Engine.RuleCount} rule(s) from {SpecStore.Origin("level_spec")}, {g.Features.Count} features, {g.Happenings.Count} happenings");
        }

        internal static void End() { Engine = null; s_session = null; }

        /// Step 4b-f: the game rules a watch list judges (each topic its own rules; null = everything).
        internal static List<GameRule> Watched(IList<string> watch) =>
            (QASpecs.Levels?.gameRules ?? new List<GameRule>()).Where(r => QAWatch.WatchesRule(watch, r)).ToList();
        internal static bool AnyWatched(IList<string> watch) => QAGame.Readings != null && Watched(watch).Count > 0;

        /// Every captured event (before the watch filter).
        internal static void OnEvent(CapturedEvent e, double t)
        {
            if (Engine == null) return;
            try { Engine.Event(e.Name, e.Params, t); } catch (Exception x) { Warn("event", x); }
        }

        /// Called with every Live Check poll; true when a row was added.
        internal static bool Poll(double now)
        {
            if (Engine == null || s_session == null) return false;
            var g = QAGame.Readings;
            // Fix 2026-10-22 (owner's run 14:46): presses are taken every frame and a look follows at once, so two quick taps
            // on the same booster each get the readings in between
            List<string> presses;
            try { presses = g.TakePresses(); } catch (Exception x) { Warn("buttons", x); presses = new List<string>(); }
            if (presses.Count == 0 && Time.realtimeSinceStartup < s_next) return false;
            s_next = Time.realtimeSinceStartup + LookEverySec;
            try
            {
                foreach (var p in presses) { Engine.Press(p, now); Engine.Look(g.Look(now)); }
                if (presses.Count == 0) Engine.Look(g.Look(now));
            }
            catch (Exception x) { Warn("look", x); }
            return Add(Engine.Tick(now));
        }

        internal static void Finish(double now) { if (Engine != null) Add(Engine.Finish(now)); }

        static bool Add(List<ValRuleRow> rows)
        {
            foreach (var row in rows)
            {
                s_session.rules.Add(row);
                QALog.Info(Module, $"#{row.id} {row.rule} {row.verdict}{(row.planted ? " (PLANTED)" : "")}: {row.says}");
                if (row.verdict != "FAIL") continue;
                if (!row.planted) QAValidator.MarkFail();
                var name = $"VAL_rule{row.id}_{Safe(row.rule)}.png";
                row.screenshot = "screenshots/" + name;
                var captured = row;
                QACapture.Request(Path.Combine(s_session.runFolder, "screenshots", name), ok => { if (!ok) captured.screenshot = null; });
            }
            return rows.Count > 0;
        }

        static void Warn(string what, Exception x)
        {
            if (s_warned) return;
            s_warned = true;
            QALog.Warn(Module, $"the {what} failed (shown once): {x.Message}");
        }

        static string Safe(string s) => new string((s ?? "rule").Select(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_').ToArray());

        // ------------------------------------------------------------------ console and self-test
        /// qa.rules.plant: the next judged reading is changed by one and marked PLANTED; it must come out FAIL.
        internal static bool Plant()
        {
            if (Engine == null) { QALog.Info(Module, "plant: Game rules is not watched in a running Live Check"); return false; }
            Engine.PlantNext = true;
            QALog.Info(Module, "planted: the next game rule judged gets a reading off by one (marked PLANTED, kept out of counts); it must FAIL");
            return true;
        }

        /// qa.rules.now: every feature read three ways now (no session needed, nothing recorded).
        internal static List<string> Now()
        {
            var g = QAGame.Readings;
            if (g == null) return new List<string> { "this game gives no readings" };
            var look = g.Look(0);
            var lines = new List<string> { $"screen {look.screen ?? "?"} · level {look.level} · board: {(look.fossilsShown < 0 ? "none" : $"{look.fossilsShown} fossils shown, {look.wrongShown} red X")}" };
            foreach (var f in g.Features)
            {
                string R(int? v) => v?.ToString() ?? "-";
                var stored = f.stored ? R(g.Stored(f.id)) : "-";
                lines.Add($"{f.name}: on screen {R(look.Screen(f.id))}{(look.how.TryGetValue(f.id, out var how) && how != null ? " (" + how + ")" : "")} · save {R(look.Save(f.id))} · stored {stored}{(f.HasEvent ? $" · event {f.eventName}.{f.eventParam}" : "")}");
            }
            var rules = QASpecs.Levels?.gameRules?.Count ?? 0;
            lines.Add($"{rules} rule(s) in level_spec {SpecStore.Origin("level_spec")}; {g.Happenings.Count} happenings: {string.Join(", ", g.Happenings.Select(h => h.word))}");
            return lines;
        }

        /// The instruments (R8.2): the game gives readings, and the judge fails a planted disagreement.
        internal static List<ProbeRecord> SelfTest()
        {
            var list = new List<ProbeRecord>();
            var g = QAGame.Readings;
            if (g == null) list.Add(new ProbeRecord { name = "rules readings", selfTest = "FAIL", detail = "the game adapter gives no readings (QAGame.Readings)" });
            else
            {
                string detail; var ok = true;
                try { var look = g.Look(0); detail = $"{g.Features.Count} features, {g.Happenings.Count} happenings; now on {look.screen ?? "?"}, {look.onScreen.Count(x => x.Value != null)} drawn, {look.inSave.Count(x => x.Value != null)} saved"; ok = g.Features.Count > 0; }
                catch (Exception e) { ok = false; detail = "the readings failed: " + e.Message; }
                list.Add(new ProbeRecord { name = "rules readings", selfTest = ok ? "PASS" : "FAIL", detail = detail });
            }
            var (agree, planted) = JudgeControl();
            list.Add(new ProbeRecord { name = "rules judge", selfTest = agree == "PASS" && planted == "FAIL" ? "PASS" : "FAIL", detail = $"a hint used, 3 -> 2 everywhere: {agree} (must PASS); the same with the screen off by one: {planted} (must FAIL)" });
            return list;
        }

        /// A hint used with fake readings: all agree, then the same with a planted reading. Shared with SELF-VAL-013/014.
        internal static (string agree, string planted) JudgeControl()
        {
            string Run(bool plant)
            {
                var f = new RuleFeature { id = "hint", name = "Hint", screen = true, save = true, eventName = "bi_resource_event", eventParam = "balance", screens = new List<string> { "screen.gameplay" } };
                var h = new RuleHappening { word = "a hint used", by = "button", what = "gameplay.hint" };
                var e = new GameRulesEngine(new[] { new GameRule { id = "SELF", feature = "Hint", when = "a hint used", change = "-1" } }, new[] { f }, new[] { h }, 5, _ => null) { PlantNext = plant };
                GameLook L(double t, int v) { var l = new GameLook { t = t, screen = "screen.gameplay" }; l.onScreen["hint"] = v; l.inSave["hint"] = v; return l; }
                e.Look(L(0, 3));
                e.Press("gameplay.hint", 0.1);
                e.Event("bi_resource_event", new Dictionary<string, object> { { "balance", 2L } }, 0.1);
                for (var t = 0.25; t < 2; t += 0.25) { e.Look(L(t, 2)); e.Tick(t); }
                e.Finish(3);
                return e.Rows.LastOrDefault()?.verdict ?? "none";
            }
            return (Run(false), Run(true));
        }
    }
}
