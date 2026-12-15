using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace QA.Automation.SelfSuite
{
    // WP-AUTO step 4b-e self-tests (SIGNATURE_INDEX section 22): game rules judged with fake looks, so they run in the
    // Editor too. SELF-VAL-014 is the negative control (a planted reading must make the row FAIL).

    static class RulesSelf
    {
        public static RuleFeature Hint => new RuleFeature { id = "hint", name = "Hint", screen = true, save = true, stored = true, eventName = "bi_resource_event", eventParam = "balance", eventMatch = new Dictionary<string, string> { { "virtual_currency_name", "broom" } }, screens = new List<string> { "screen.gameplay" } };
        public static RuleFeature Hearts => new RuleFeature { id = "hearts", name = "Hearts", screen = true, save = true, screens = new List<string> { "screen.gameplay" } };
        public static RuleFeature Fossils => new RuleFeature { id = "fossils", name = "Fossils found", screen = true, save = true, screens = new List<string> { "screen.gameplay" } };
        public static RuleFeature Level => new RuleFeature { id = "level", name = "Level", screen = true, save = true, screens = new List<string> { "screen.gameplay", "screen.home" } };
        public static RuleHappening[] Happenings => new[]
        {
            new RuleHappening { word = "a hint used", by = "button", what = "gameplay.hint", ifCond = "hint>0", eventMatch = new Dictionary<string, string> { { "flow_type", "sink" } } },
            new RuleHappening { word = "a magnifier used", by = "button", what = "gameplay.magnifier" },
            new RuleHappening { word = "a wrong reveal", by = "cells", what = "wrong", ifCond = "tut.mistake=1" },
            new RuleHappening { word = "the first wrong reveal", by = "cells", what = "wrong", ifCond = "tut.mistake=0" },
            new RuleHappening { word = "a fossil revealed", by = "cells", what = "fossil" },
            new RuleHappening { word = "a level won", by = "event", what = "game_over", judgeOn = "screen.home", eventMatch = new Dictionary<string, string> { { "context", "1" } } },
            new RuleHappening { word = "the level is back", by = "button", what = "gameplay.back", judgeOn = "screen.gameplay", cancelOn = "game_start", comeBack = true },
        };
        public static GameRule Rule(string id, string feature, string when, string change, string readings = null, double? wait = null) =>
            new GameRule { id = id, feature = feature, when = when, change = change, readings = readings, waitSec = wait };

        public static GameRulesEngine Engine(params GameRule[] rules) =>
            new GameRulesEngine(rules, new[] { Hint, Hearts, Fossils, Level }, Happenings, 5, f => f == "hint" ? StoredHint : (int?)null);
        public static int? StoredHint = 3;

        /// A look: the screen on top, the values drawn there and saved, the board.
        public static GameLook Look(double t, string screen = "screen.gameplay", int hint = 3, int hearts = 2, int fossils = 1, int level = 4, int wrong = 0, int mistake = 1, bool drawn = true, int? hintSaved = null, int? hintDrawn = null, int? fossilsShown = null, int? fossilsSaved = null)
        {
            var l = new GameLook { t = t, screen = screen, level = level, fossilsShown = screen == "screen.gameplay" ? fossilsShown ?? fossils : -1, wrongShown = screen == "screen.gameplay" ? wrong : -1 };
            l.inSave["hint"] = hintSaved ?? hint; l.inSave["hearts"] = hearts; l.inSave["fossils"] = fossilsSaved ?? fossils; l.inSave["level"] = level;
            l.prefs["tut.mistake"] = mistake;
            var at = new Dictionary<string, int?>();
            if (drawn && screen == "screen.gameplay") { at["hint"] = hintDrawn ?? hint; at["hearts"] = hearts; at["fossils"] = fossils; at["level"] = level; }
            if (drawn && screen == "screen.home") at["level"] = level;
            l.onScreenAt[screen] = at;
            foreach (var kv in at) l.onScreen[kv.Key] = kv.Value;
            return l;
        }

        public static Dictionary<string, object> Broom(long balance, string flow = "sink") => new Dictionary<string, object> { { "virtual_currency_name", "broom" }, { "flow_type", flow }, { "balance", balance } };

        /// Looks every 0.25 s from t0 to t1, made by f(t); Tick after each.
        public static void Play(GameRulesEngine e, double t0, double t1, Func<double, GameLook> f)
        {
            for (var t = t0; t <= t1 + 1e-9; t += 0.25) { e.Look(f(t)); e.Tick(t); }
        }

        public static string Rows(GameRulesEngine e) => string.Join(" | ", e.Rows.Select(r => $"{r.rule} {r.verdict}: {r.says}"));
    }

    [QATest("SELF-VAL-013", "Game rules: readings agree PASS; screen and save disagree FAIL; no event FAIL; a screen still moving settles; not seen; wrong reveals by the tutorial; a magnifier's fossil; come back; cancel; the changes", NeedsEnvironment = false)]
    public sealed class GameRulesJudge : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("a hint used, 3 -> 2 on screen, in the save and in the event: PASS, in words");
            var e = RulesSelf.Engine(RulesSelf.Rule("GR-01", "Hint", "a hint used", "-1", "screen, save, event"));
            e.Look(RulesSelf.Look(0, hint: 3));
            e.Press("gameplay.hint", 0.1); e.Event("bi_resource_event", RulesSelf.Broom(2), 0.1);
            RulesSelf.Play(e, 0.25, 2, t => RulesSelf.Look(t, hint: 2));
            var r = e.Rows.Single();
            ctx.Assert.True(r.verdict == "PASS" && r.says.Contains("3 - 1 = 2") && r.says.Contains("on screen 2") && r.says.Contains("in the save 2") && r.says.Contains("balance 2"), "PASS: " + r.says, "GameRulesEngine.Judge");

            ctx.Step("the button still shows 3 while the save says 2: FAIL, the wrong reading named");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-01", "Hint", "a hint used", "-1", "screen, save, event"));
            e.Look(RulesSelf.Look(0, hint: 3));
            e.Press("gameplay.hint", 0.1); e.Event("bi_resource_event", RulesSelf.Broom(2), 0.1);
            RulesSelf.Play(e, 0.25, 2, t => RulesSelf.Look(t, hint: 2, hintDrawn: 3));
            r = e.Rows.Single();
            ctx.Assert.True(r.verdict == "FAIL" && r.says.Contains("on screen 3 (wrong)") && r.says.Contains("the rule says 3 - 1 = 2"), "FAIL: " + r.says, "GameRulesEngine.Judge");

            ctx.Step("no event within the time: FAIL 'not sent'; a hint pressed at 0 (an ad) is not 'a hint used'");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-01", "Hint", "a hint used", "-1", "screen, save, event"));
            e.Look(RulesSelf.Look(0, hint: 3)); e.Press("gameplay.hint", 0.1);
            RulesSelf.Play(e, 0.25, 6, t => RulesSelf.Look(t, hint: 2));
            r = e.Rows.Single();
            ctx.Assert.True(r.verdict == "FAIL" && r.says.Contains("not sent within 5 s"), "no event: " + r.says, "GameRulesEngine.Judge");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-01", "Hint", "a hint used", "-1"));
            e.Look(RulesSelf.Look(0, hint: 0)); e.Press("gameplay.hint", 0.1);
            RulesSelf.Play(e, 0.25, 6, t => RulesSelf.Look(t, hint: 0));
            ctx.Assert.Equal(0, e.Rows.Count, "at 0 the button offers an ad: no rule judged (if hint>0)", "GameRulesEngine.Open");

            ctx.Step("the screen moves late (3 for a while, then 2): judged once it settles, PASS");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-01", "Hint", "a hint used", "-1", "screen, save", 3));
            e.Look(RulesSelf.Look(0, hint: 3)); e.Press("gameplay.hint", 0.1);
            RulesSelf.Play(e, 0.25, 4, t => RulesSelf.Look(t, hint: 2, hintDrawn: t < 0.6 ? 3 : 2));
            r = e.Rows.Single();
            ctx.Assert.True(r.verdict == "PASS" && r.screen == 2, "settled: " + r.says, "GameRulesEngine.Ready");

            ctx.Step("a reading never drawn: NOT SEEN, never a failure");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-01", "Hint", "a hint used", "-1", "screen, save"));
            e.Look(RulesSelf.Look(0, hint: 3)); e.Press("gameplay.hint", 0.1);
            RulesSelf.Play(e, 0.25, 2, t => RulesSelf.Look(t, hint: 2, drawn: false));
            r = e.Rows.Single();
            ctx.Assert.True(r.verdict == "NOT SEEN" && e.Counts().fail == 0 && r.says.Contains("not seen within 1 s"), "not seen: " + r.says, "GameRulesEngine.Judge");

            ctx.Step("a red X: after the mistake tutorial -1 heart; the very first one costs nothing");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-05", "Hearts", "a wrong reveal", "-1"), RulesSelf.Rule("GR-05b", "Hearts", "the first wrong reveal", "same"), RulesSelf.Rule("GR-09", "Fossils found", "a wrong reveal", "same"));
            e.Look(RulesSelf.Look(0, hearts: 2, wrong: 0, mistake: 1));
            RulesSelf.Play(e, 0.25, 2, t => RulesSelf.Look(t, hearts: 1, wrong: 1, mistake: 1));
            ctx.Assert.Equal("GR-05 PASS, GR-09 PASS", string.Join(", ", e.Rows.Select(x => $"{x.rule} {x.verdict}")), "a wrong reveal: hearts -1, fossils the same (" + RulesSelf.Rows(e) + ")", "cells wrong + if tut.mistake=1");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-05", "Hearts", "a wrong reveal", "-1"), RulesSelf.Rule("GR-05b", "Hearts", "the first wrong reveal", "same"));
            e.Look(RulesSelf.Look(0, hearts: 2, wrong: 0, mistake: 0));
            RulesSelf.Play(e, 0.25, 2, t => RulesSelf.Look(t, hearts: 2, wrong: 1, mistake: 1));
            ctx.Assert.Equal("GR-05b PASS", string.Join(", ", e.Rows.Select(x => $"{x.rule} {x.verdict}")), "the first wrong reveal: the condition is read just before (" + RulesSelf.Rows(e) + ")", "if tut.mistake=0");

            ctx.Step("a magnifier's fossil is not also 'a fossil revealed'; a tap on the board is");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-03", "Fossils found", "a magnifier used", "+1"), RulesSelf.Rule("GR-08", "Fossils found", "a fossil revealed", "+1"));
            e.Look(RulesSelf.Look(0, fossils: 1)); e.Press("gameplay.magnifier", 0.1);
            RulesSelf.Play(e, 0.25, 2, t => RulesSelf.Look(t, fossils: 2));
            RulesSelf.Play(e, 4, 6, t => RulesSelf.Look(t, fossils: t < 4.4 ? 2 : 3));
            ctx.Assert.Equal("GR-03 PASS, GR-08 PASS", string.Join(", ", e.Rows.Select(x => $"{x.rule} {x.verdict}")), "one row each (" + RulesSelf.Rows(e) + ")", "GameRulesEngine.AbsorbSec");

            ctx.Step("a level won is judged on Home ('LEVEL n'), not on the gameplay screen it left");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-10", "Level", "a level won", "+1", "screen, save", 600));
            e.Look(RulesSelf.Look(0, level: 4));
            e.Event("game_over", new Dictionary<string, object> { { "context", 1L } }, 0.1);
            RulesSelf.Play(e, 0.25, 3, t => RulesSelf.Look(t, level: 5));                 // still on the gameplay screen: Home not shown yet
            ctx.Assert.Equal(0, e.Rows.Count, "not judged while Home isn't shown", "judgeOn");
            RulesSelf.Play(e, 3.25, 5, t => RulesSelf.Look(t, "screen.home", level: 5));
            r = e.Rows.Single();
            ctx.Assert.True(r.verdict == "PASS" && r.says.Contains("4 + 1 = 5"), "on Home: " + r.says, "judgeOn screen.home");

            ctx.Step("Back to Home, then the level again: judged only once it is back; a new game_start cancels it");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-15", "Hearts", "the level is back", "same", "screen, save", 600));
            e.Look(RulesSelf.Look(0, hearts: 1)); e.Press("gameplay.back", 0.1);
            RulesSelf.Play(e, 0.25, 1, t => RulesSelf.Look(t, hearts: 1));                // still drawn for a moment
            ctx.Assert.Equal(0, e.Rows.Count, "not judged before the level was left", "comeBack");
            RulesSelf.Play(e, 1.25, 3, t => RulesSelf.Look(t, "screen.home", hearts: 1));
            RulesSelf.Play(e, 3.25, 5, t => RulesSelf.Look(t, hearts: 1));
            r = e.Rows.Single();
            ctx.Assert.True(r.verdict == "PASS", "back as it was: " + r.says, "comeBack");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-15", "Hearts", "the level is back", "same", "screen, save", 600));
            e.Look(RulesSelf.Look(0, hearts: 1)); e.Press("gameplay.back", 0.1);
            RulesSelf.Play(e, 0.25, 2, t => RulesSelf.Look(t, "screen.home"));
            e.Event("game_start", new Dictionary<string, object>(), 2.1);
            e.Tick(2.2);
            ctx.Assert.Equal("SKIPPED", e.Rows.Single().verdict, "the level started again: " + e.Rows.Single().says, "cancelOn");

            // fixes of 2026-10-22, each a replay of the owner's run 14:46
            ctx.Step("fix (row #2): the save changes before the fossil is drawn; 'before' is the look before both, PASS");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-08", "Fossils found", "a fossil revealed", "+1"));
            e.Look(RulesSelf.Look(0, fossils: 1));
            e.Look(RulesSelf.Look(0.1, fossils: 2, fossilsShown: 1));                  // saved, not drawn yet
            RulesSelf.Play(e, 0.2, 2, t => RulesSelf.Look(t, fossils: 2));
            r = e.Rows.Single();
            ctx.Assert.True(r.verdict == "PASS" && r.before == 1, "drawn late: " + r.says, "GameRulesEngine.BoardBase");

            ctx.Step("fix (row #8): two fossils 0.2 s apart: each judged with the readings in between, PASS twice");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-08", "Fossils found", "a fossil revealed", "+1"));
            e.Look(RulesSelf.Look(0, fossils: 1));
            e.Look(RulesSelf.Look(0.1, fossils: 2)); e.Tick(0.1);
            e.Look(RulesSelf.Look(0.3, fossils: 3)); e.Tick(0.3);
            RulesSelf.Play(e, 0.4, 2, t => RulesSelf.Look(t, fossils: 3));
            ctx.Assert.Equal("PASS 1>2, PASS 2>3", string.Join(", ", e.Rows.Select(x => $"{x.verdict} {x.before}>{x.screen}")), "two reveals (" + RulesSelf.Rows(e) + ")", "GameRulesEngine.Freeze");

            ctx.Step("fix (rows #30-#32): two hint taps with a look between: each gets its own readings and its own event, PASS twice");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-01", "Hint", "a hint used", "-1", "screen, save, event"));
            e.Look(RulesSelf.Look(0, hint: 3));
            e.Press("gameplay.hint", 0.1); e.Event("bi_resource_event", RulesSelf.Broom(2), 0.1); e.Look(RulesSelf.Look(0.1, hint: 2));
            e.Event("bi_resource_event", RulesSelf.Broom(1), 0.2); e.Press("gameplay.hint", 0.2); e.Look(RulesSelf.Look(0.2, hint: 1));
            RulesSelf.Play(e, 0.3, 2, t => RulesSelf.Look(t, hint: 1));
            ctx.Assert.Equal("PASS 3>2 ev 2, PASS 2>1 ev 1", string.Join(", ", e.Rows.Select(x => $"{x.verdict} {x.before}>{x.screen} ev {x.@event}")), "two taps (" + RulesSelf.Rows(e) + ")", "GameRulesEngine.Hear (one event, one action)");
            ctx.Step("two taps with no look between: the first can't be read (NOT SEEN, its event checked), the second PASS");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-01", "Hint", "a hint used", "-1", "screen, save, event"));
            e.Look(RulesSelf.Look(0, hint: 3));
            e.Press("gameplay.hint", 0.1); e.Event("bi_resource_event", RulesSelf.Broom(2), 0.1);
            e.Event("bi_resource_event", RulesSelf.Broom(1), 0.12); e.Press("gameplay.hint", 0.12);
            RulesSelf.Play(e, 0.25, 2, t => RulesSelf.Look(t, hint: 1));
            ctx.Assert.Equal("NOT SEEN ev 2, PASS ev 1", string.Join(", ", e.Rows.Select(x => $"{x.verdict} ev {x.@event}")), "two taps in one look (" + RulesSelf.Rows(e) + ")", "GameRulesEngine.Freeze cut");

            ctx.Step("fix (BlueStacks replay, level 2): the last fossil while a level won is open still gets its row");
            // the game's win, in one frame: the level moves on and the level's save is cleared (GameManager.Logic.cs:274-278)
            e = RulesSelf.Engine(RulesSelf.Rule("GR-08", "Fossils found", "a fossil revealed", "+1"), RulesSelf.Rule("GR-10", "Level", "a level won", "+1", "save", 600));
            e.Look(RulesSelf.Look(0, fossils: 3, level: 4));
            e.Event("game_over", new Dictionary<string, object> { { "context", 1L } }, 0.05);
            RulesSelf.Play(e, 0.1, 2, t => RulesSelf.Look(t, fossils: 4, fossilsSaved: 0, level: 5));
            r = e.Rows.FirstOrDefault(x => x.rule == "GR-08");
            ctx.Assert.True(r != null && r.verdict == "PASS" && r.before == 3 && r.screen == 4 && r.says.Contains("save not judged"), "last fossil: " + RulesSelf.Rows(e), "GameRulesEngine.Look levelEnded");

            ctx.Step("fix (row #13): a hint tap the game doesn't use (its tutorial step): nothing changed, SKIPPED with the reason");
            e = RulesSelf.Engine(RulesSelf.Rule("GR-01", "Hint", "a hint used", "-1", "screen, save, event"));
            e.Look(RulesSelf.Look(0, hint: 3)); e.Press("gameplay.hint", 0.1);
            RulesSelf.Play(e, 0.25, 20, t => RulesSelf.Look(t, hint: 3));
            r = e.Rows.Single();
            ctx.Assert.True(r.verdict == "SKIPPED" && r.says.Contains("nothing changed") && e.Counts().fail == 0, "ignored tap: " + r.says, "GameRulesEngine.Judge nothing changed");

            ctx.Step("the changes in words: flips, + another feature shown, a range");
            ctx.Assert.Equal((int?)1, GameRulesEngine.Expected("flips", 0, null, out var t1, out _), "flips 0 -> 1 (" + t1 + ")", "GameRulesEngine.Expected");
            ctx.Assert.Equal((int?)4, GameRulesEngine.Expected("+Chapter reward hint", 3, 1, out var t2, out _), "+ the reward shown (" + t2 + ")", "GameRulesEngine.Expected");
            GameRulesEngine.Expected("range:0..3", 2, null, out var t3, out var range);
            ctx.Assert.True(range != null && range(3) && !range(4), "range:0..3 (" + t3 + ")", "GameRulesEngine.Expected");

            ctx.Step("step 4b-f: each topic holds its rules; rule-only topics come after the events' ones; no Game rules chip");
            var plan = new TrackingPlanSpec { events = new List<EventSpec> { new EventSpec { name = "bi_resource_event", topic = "Boosters" }, new EventSpec { name = "tutorial", topic = "Tutorials" } } };
            var rules = new List<GameRule> { RulesSelf.Rule("GR-01", "Hint", "a hint used", "-1"), RulesSelf.Rule("GR-08", "Fossils found", "a fossil revealed", "+1"), RulesSelf.Rule("GR-16", "Hearts", "the first wrong reveal", "same"), RulesSelf.Rule("GR-99", "Level", "a level won", "+1") };
            rules[0].topic = "Boosters"; rules[1].topic = "Playing a level"; rules[2].topic = "Tutorials; Hearts and losing";
            var topics = QAWatch.Topics(plan, false, false, rules);
            ctx.Assert.Equal("Boosters, Tutorials, Playing a level, Hearts and losing, Other events", string.Join(", ", topics.Select(x => x.id)), "the topics", "QAWatch.Topics");
            ctx.Assert.True(topics.First(x => x.id == "Boosters").about.Contains("bi_resource_event") && topics.First(x => x.id == "Boosters").about.Contains("Hint"), "Boosters says its events and what the game does: " + topics.First(x => x.id == "Boosters").about, "QAWatch.About");
            ctx.Assert.True(topics.All(x => x.id != QAWatch.GameRules), "no separate Game rules chip", "QAWatch.Topics");
            var tut = new List<string> { "Tutorials" };
            ctx.Assert.Equal("GR-16", string.Join(",", rules.Where(x => QAWatch.WatchesRule(tut, x)).Select(x => x.id)), "Tutorials watches its rule only", "QAWatch.WatchesRule");
            ctx.Assert.True(QAWatch.WatchesRule(null, rules[3]) && QAWatch.WatchesRule(new List<string> { QAWatch.GameRules }, rules[3]), "everything, and the old Game rules choice, watch every rule", "QAWatch.WatchesRule");

            ctx.Step("step 4b-f: the wrong-tap tutorial popup: shown on the first wrong reveal PASS; missing FAIL (a board change is never skipped)");
            var popup = new RuleFeature { id = "tutorial.mistake", name = "Wrong-tap tutorial", screen = true, screens = new List<string> { "popup.mistake_tutorial" } };
            var hap = new[] { new RuleHappening { word = "the first wrong reveal", by = "cells", what = "wrong", ifCond = "tut.mistake=0" } };
            GameLook P(double t, int wrong, int shown) { var l = RulesSelf.Look(t, wrong: wrong, mistake: wrong > 0 ? 1 : 0); l.onScreen["tutorial.mistake"] = shown; return l; }
            foreach (var shows in new[] { 1, 0 })
            {
                e = new GameRulesEngine(new[] { RulesSelf.Rule("GR-16", "Wrong-tap tutorial", "the first wrong reveal", "=1", "screen", 2) }, new[] { popup }, hap, 5, _ => null);
                e.Look(P(0, 0, 0));
                RulesSelf.Play(e, 0.25, 4, t => P(t, 1, shows));
                r = e.Rows.Single();
                ctx.Assert.Equal(shows == 1 ? "PASS" : "FAIL", r.verdict, "popup " + (shows == 1 ? "shown" : "missing") + ": " + r.says, "GR-16");
            }
            yield break;
        }
    }

    [QATest("SELF-VAL-014", "Control: a hint used with the button's reading planted one off: FAIL", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class GameRulesPlanted : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var e = RulesSelf.Engine(RulesSelf.Rule("GR-01", "Hint", "a hint used", "-1", "screen, save, event"));
            e.PlantNext = true;
            e.Look(RulesSelf.Look(0, hint: 3));
            e.Press("gameplay.hint", 0.1); e.Event("bi_resource_event", RulesSelf.Broom(2), 0.1);
            RulesSelf.Play(e, 0.25, 2, t => RulesSelf.Look(t, hint: 2));
            QALog.Info("test", "SELF-VAL-014 rows: " + RulesSelf.Rows(e));
            ctx.Assert.Equal("PASS", e.Rows.Single().verdict, "the planted row (" + RulesSelf.Rows(e) + ")", "qa.rules.plant");
            yield break;
        }
    }
}
