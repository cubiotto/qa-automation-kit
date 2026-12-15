using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace QA.Automation.Suites.Flow
{
    // WP-AUTO step 3b (D-069, SIGNATURE_INDEX section 14.1): the feature unlocks as a test template. Written once in Core: no
    // game type, only ILevelPlay (the game map's roles and the win hook), the Live Check's unlock probe and its rule
    // (UnlockCheckpoints, UnlockJudge.Expected), and the expected results (unlock_flow, frozen, D-037).

    /// One level to check a feature at, and how it is reached.
    public sealed class UnlockCase
    {
        public string Feature;
        public int Level;
        /// "gameplay.enter" (open the level) or "level.change" (win the level before it).
        public string Checkpoint;
        public string Expected;
        /// Why this level: "the level before it unlocks", "its unlock level", "its last level", "the level after its last".
        public string Why;
        public override string ToString() => $"{Feature} at level {Level} ({Why}, {Checkpoint}): expected {Expected}";
    }

    public static class FlowUnlock
    {
        public const string Source = "unlock_flow (Feature unlocks)";

        /// How the probe reads a feature: when the gameplay screen appears, or when the level changes; null when neither.
        public static string CheckpointOf(IUnlockProbe probe, string feature, string gameplayScreen)
        {
            if (probe == null) return null;
            if ((probe.FeaturesAt("gameplay.enter", gameplayScreen) ?? new List<string>()).Contains(feature)) return "gameplay.enter";
            if ((probe.FeaturesAt("level.change", gameplayScreen) ?? new List<string>()).Contains(feature)) return "level.change";
            return null;
        }

        /// The levels of one Feature-unlocks row: the level before the unlock and the unlock level; with an "until" level,
        /// that level and the one after it too. Levels outside 1..levelCount are left out, and so is a level reached by a
        /// win when there is no level before it.
        public static List<UnlockCase> Cases(UnlockSpec u, IUnlockProbe probe, int levelCount, string gameplayScreen)
        {
            var list = new List<UnlockCase>();
            var checkpoint = CheckpointOf(probe, u?.feature, gameplayScreen);
            if (u == null || checkpoint == null) return list;
            var wanted = new List<(int level, string why)> { (u.unlockLevel - 1, "the level before it unlocks"), (u.unlockLevel, "its unlock level") };
            if (u.untilLevel.HasValue) { wanted.Add((u.untilLevel.Value, "its last level")); wanted.Add((u.untilLevel.Value + 1, "the level after its last")); }
            var lowest = checkpoint == "level.change" ? 2 : 1;
            foreach (var (level, why) in wanted)
            {
                if (level < lowest || (levelCount > 0 && level > levelCount) || list.Any(c => c.Level == level)) continue;
                list.Add(new UnlockCase { Feature = u.feature, Level = level, Checkpoint = checkpoint, Expected = UnlockJudge.Expected(u, level), Why = why });
            }
            return list;
        }

        /// "Hint booster: locked before level 3, usable from level 3" (Rules guide: "... from level 2 to 5, then hidden").
        public static string Title(UnlockSpec u)
        {
            var name = QAWords.Feature(u.feature);
            var t = $"{name}: {u.before} before level {u.unlockLevel}, {u.after} from level {u.unlockLevel}";
            return u.untilLevel.HasValue ? $"{t} to {u.untilLevel.Value}, then {u.before} again" : t;
        }

        /// The feature's rows at one checkpoint (and its lock label's), judged by a fresh copy of the Live Check's engine.
        /// Rows still PENDING settle through engine.Tick.
        public static (UnlockCheckpoints engine, List<ValUnlockRow> rows) Judge(UnlockFlowSpec spec, IUnlockProbe probe, string feature, string checkpoint, double t, int level, string screen, string tutorial = null)
        {
            var engine = new UnlockCheckpoints(spec, probe);
            var rows = engine.Checkpoint(checkpoint, t, level, screen).Where(r => r.feature == feature || r.feature == feature + ".label" || (tutorial != null && r.feature == tutorial)).ToList();
            return (engine, rows);
        }

        /// A copy of the expected results with one row's unlock level planted one higher (control FLOW-UNLOCK-901).
        public static UnlockFlowSpec PlantLevel(UnlockFlowSpec spec, string feature, int by = 1)
        {
            var copy = JsonConvert.DeserializeObject<UnlockFlowSpec>(JsonConvert.SerializeObject(spec));
            var u = copy.unlocks.First(x => x.feature == feature);
            u.unlockLevel += by;
            if (!string.IsNullOrEmpty(u.lockedLabel)) u.lockedLabel = "LEVEL " + u.unlockLevel;
            u.source = $"PLANTED: unlock level {u.unlockLevel - by} -> {u.unlockLevel}";
            return copy;
        }

        /// One check in plain words: "Hint booster at level 2: locked, as expected".
        public static string Says(ValUnlockRow r)
        {
            var at = $"{QAWords.Feature(r.feature)} at level {r.level}";
            switch (r.verdict)
            {
                case "PASS": return $"{at}: {r.expected}, as expected{(r.screen == null ? " (judged on the game rule: it is not a screen of the game)" : "")}";
                case "FAIL": return $"{at}: expected {r.expected}, but the game rule says {r.code ?? "nothing"} and the screen shows {r.screen ?? "nothing"}";
                case "SKIPPED": return $"{at}: skipped, {r.detail}";
                default: return $"{at}: {QAWords.Verdict(r.verdict).ToLowerInvariant()}{(r.detail != null ? ", " + r.detail : "")}";
            }
        }

        // ------------------------------------------------------------------ on the device

        /// Every case of a feature, one after the other; the rows go into the test's record (the report's Feature unlocks).
        public static IEnumerator Run(QAContext ctx, string feature, UnlockFlowSpec spec, bool planted, Action<List<ValUnlockRow>> done, int? onlyLevel = null)
        {
            var play = QAGame.Play ?? throw new QASkipException("this game's adapter gives no level play (ILevelPlay)");
            var probe = QAUnlockMonitor.Probe ?? throw new QASkipException("this game's adapter gives no unlock probe");
            var u = spec?.unlocks.FirstOrDefault(x => x.feature == feature) ?? throw new InvalidOperationException($"no Feature-unlocks row '{feature}' in the expected results");
            var cases = Cases(u, probe, play.LevelCount, play.GameplayScreen).Where(c => onlyLevel == null || c.Level == onlyLevel).ToList();
            if (cases.Count == 0)
                throw new QASkipException(CheckpointOf(probe, feature, play.GameplayScreen) == null
                    ? $"the unlock probe of this game reads '{feature}' neither when a level opens nor when the level changes"
                    : $"no level to check: unlock level {u.unlockLevel}, the game has {play.LevelCount} levels");
            QALog.Info("flow", $"{ctx.TestId}: {cases.Count} case(s): {string.Join(" | ", cases)}");

            QAStateGuard.CaptureIfNeeded();                                 // the run puts the save back (RULES R7.2)
            yield return AdsOff(ctx, play);
            var all = new List<ValUnlockRow>();
            foreach (var c in cases)
            {
                List<ValUnlockRow> rows = null;
                yield return One(ctx, play, probe, spec, u, c, planted, r => rows = r);
                foreach (var r in rows)
                {
                    r.planted = planted;
                    ctx.Record.unlocks.Add(r);
                    QALog.Info("flow", $"{ctx.TestId} u{r.id} {r}{(planted ? " (PLANTED)" : "")} | code: {r.codeHow} | screen: {r.screenHow}");
                }
                all.AddRange(rows);
            }
            done?.Invoke(all);
        }

        /// The test's result from its rows: a failed check fails it (R7.8 form); nothing judged at all is SKIPPED.
        public static void Decide(QAContext ctx, List<ValUnlockRow> rows, UnlockSpec u)
        {
            var bad = rows.Where(r => r.verdict == "FAIL").ToList();
            if (bad.Count > 0)
            {
                var r = bad[0];
                throw new QAAssertionException($"{QAWords.Feature(r.feature)} at level {r.level}{(bad.Count > 1 ? $" (and {bad.Count - 1} more check{(bad.Count > 2 ? "s" : "")} failed)" : "")}",
                    r.expected, $"the game rule says {r.code ?? "nothing"}, the screen shows {r.screen ?? "nothing"}", $"{r.source}{(r.row != null ? " · " + r.row : "")} (unlock_flow r{r.revision})");
            }
            var judged = rows.Where(r => r.verdict == "PASS").ToList();
            if (judged.Count == 0)
                throw new QASkipException(rows.Count == 0 ? "nothing was read at those levels" : string.Join("; ", rows.Select(Says).Distinct()));
            ctx.Assert.True(true, $"{judged.Count} check(s) passed: {string.Join("; ", judged.Select(Says))}", $"{u.source} · {u.row}");
        }

        /// Ads off for an automatic run (D-069); the TRK template uses it too.
        public static IEnumerator AdsOff(QAContext ctx, ILevelPlay play)
        {
            if (play.AdsOn != true) { QALog.Info("flow", play.AdsOn == false ? "ads are already off" : "whether ads are on can't be read: left as they are"); yield break; }
            ctx.Step("switch ads off for this automatic run (D-069): no real ad may stop it, and nothing taps an ad");
            yield return play.SwitchAdsOff(ctx);
            ctx.Assert.True(play.AdsOn == false, "ads are off for this run (they come back on when the game restarts)", "D-069; D-054 (1)");
        }

        /// The feature's own tutorial, left not done at this case so the game shows it where it should: at the unlock level
        /// it must show, at the level before it must not. Null when the row has none, the probe doesn't read it when a
        /// level opens, or the case is not one of those two levels.
        public static string TutorialOf(UnlockSpec u, UnlockCase c, IUnlockProbe probe, string gameplayScreen)
        {
            if (u == null || c == null || string.IsNullOrEmpty(u.tutorial) || c.Checkpoint != "gameplay.enter") return null;
            if (c.Level != u.unlockLevel && c.Level != u.unlockLevel - 1) return null;
            return (probe?.FeaturesAt("gameplay.enter", gameplayScreen) ?? new List<string>()).Contains(u.tutorial) ? u.tutorial : null;
        }

        /// One case: open the level (or win the level before it), let the screen settle, judge, wait out what is pending.
        /// Pictures only where the screen is the evidence (not for a check judged on the game rule or skipped): the feature
        /// at the level; at its unlock level the tutorial on screen, then the feature once the tutorial is over.
        static IEnumerator One(QAContext ctx, ILevelPlay play, IUnlockProbe probe, UnlockFlowSpec spec, UnlockSpec u, UnlockCase c, bool planted, Action<List<ValUnlockRow>> result)
        {
            var win = c.Checkpoint == "level.change";
            var open = win ? c.Level - 1 : c.Level;
            var tutorial = planted ? null : TutorialOf(u, c, probe, play.GameplayScreen);
            var tutorialDue = tutorial != null && c.Level == u.unlockLevel;
            yield return OpenLevel(ctx, play, probe, open, win ? $"to win it and reach level {c.Level}, {c.Why}" : c.Why, tutorial, waitForInput: !tutorialDue);
            if (win)
            {
                ctx.Step($"win level {open}");
                yield return play.WinLevel(ctx);
                yield return ctx.WaitUntil($"the saved level is {c.Level} after the win", () => play.Level == c.Level, 15f);
            }
            else yield return ctx.Idle(QAUnlockMonitor.SettleSec);           // the screen settles, as in the Live Check

            ctx.Step($"judge {QAWords.Feature(c.Feature)} at level {c.Level}: expected {c.Expected}{(tutorial != null ? $"; {QAWords.Feature(tutorial)} {(tutorialDue ? "must show" : "must not show yet")}" : "")}");
            var (engine, rows) = Judge(spec, probe, c.Feature, c.Checkpoint, ctx.Now, c.Level, QAScreens.Current(), tutorial);
            yield return Settle(ctx, engine, rows);
            if (!planted) Picture(ctx, rows, $"{c.Feature}_L{c.Level}_{(tutorialDue ? "tutorial" : c.Expected)}");

            var shown = rows.FirstOrDefault(r => r.feature == tutorial && r.screen == "shown");
            if (tutorialDue && shown != null && (probe.FeaturesAt("screen.change", play.GameplayScreen) ?? new List<string>()).Contains(c.Feature))
            {
                // the player goes through the tutorial; then the feature is read again, its button reachable by a tap now
                ctx.Step($"go through the {QAWords.Feature(tutorial)} like a player");
                yield return play.FinishTutorial(ctx, tutorial);
                yield return ctx.Idle(1.5f);
                ctx.Step($"judge {QAWords.Feature(c.Feature)} at level {c.Level} after its tutorial: expected {c.Expected}");
                var (again, after) = Judge(spec, probe, c.Feature, "screen.change", ctx.Now, c.Level, QAScreens.Current());
                after = after.Where(r => r.feature == c.Feature).ToList();
                yield return Settle(ctx, again, after);
                Picture(ctx, after, $"{c.Feature}_L{c.Level}_{c.Expected}_after_tutorial");
                rows.AddRange(after);
            }
            if (win)
            {
                yield return ctx.WaitScreen(play.WinScreen, 15f);
                yield return ctx.Do(play.WinExitAction);
            }
            result(rows);
        }

        /// Waits out the rows still PENDING (the screen may change for a moment), then gives the rest NOT SEEN.
        static IEnumerator Settle(QAContext ctx, UnlockCheckpoints engine, List<ValUnlockRow> rows)
        {
            var until = ctx.Now + 15f;
            while (rows.Any(r => r.verdict == "PENDING") && ctx.Now < until)
            {
                yield return QAWait.Seconds(0.25f);
                engine.Tick(ctx.Now);
            }
            foreach (var r in rows.Where(r => r.verdict == "PENDING")) { r.verdict = "NOT SEEN"; r.detail = (r.detail != null ? r.detail + " · " : "") + "still waiting after 15 s"; r.deadline = null; }
        }

        /// A picture of the screen for the rows the screen decided (not those judged on the game rule, nor skipped ones).
        static void Picture(QAContext ctx, List<ValUnlockRow> rows, string label)
        {
            var onScreen = rows.Where(r => r.screen != null && r.verdict != "SKIPPED").ToList();
            if (onScreen.Count == 0) return;
            var shot = ctx.Screenshot(label);
            foreach (var r in onScreen) r.screenshot = shot;
        }

        static IEnumerator OpenLevel(QAContext ctx, ILevelPlay play, IUnlockProbe probe, int level, string why, string freshTutorial, bool waitForInput)
        {
            ctx.Step($"open level {level} ({why})");
            var start = play.StartFixture(level, freshTutorial);
            foreach (var id in FixtureList.Split(start))
            {
                ctx.Step("start state", id);
                yield return ctx.Game.Fixtures.Apply(ctx, id);
            }
            yield return ctx.WaitScreen(play.HomeScreen, 15f);
            // the probe notes a gameplay entry (its level, the tutorial flags) when it sees the screen appear
            yield return ctx.WaitUntil("the unlock probe sees no level open", () => !probe.GameplayShown, 10f);
            ctx.Assert.Equal(level, play.Level, "the level Play starts", "start state " + start);
            yield return ctx.Do(play.PlayAction);
            // a tutorial due at this level covers the gameplay screen and holds the board's input until it is over
            if (waitForInput) yield return ctx.WaitScreen(play.GameplayScreen, 15f);
            yield return ctx.WaitUntil("the unlock probe sees the level open", () => probe.GameplayShown, 15f);
            if (waitForInput) yield return ctx.WaitUntil("the level takes input", () => play.LevelReady, 15f);
        }
    }

    [QATest("FLOW-UNLOCK", "Feature unlocks: each feature at the level before it unlocks and at its unlock level", TimeoutSec = 240f)]
    public sealed class FlowUnlockTest : QATestCase, IDataDrivenTest
    {
        /// One case per Feature-unlocks row (the expected results this phone uses: its own copy, or the build's).
        public IEnumerable<TestCaseInstance> Expand(QAContext ctx)
        {
            var spec = QASpecs.Unlocks;
            if (spec == null || spec.unlocks.Count == 0) { yield return new TestCaseInstance { Id = "FLOW-UNLOCK-000", Title = "Feature unlocks: no expected results to test", Data = null }; yield break; }
            foreach (var u in spec.unlocks) yield return new TestCaseInstance { Id = "FLOW-UNLOCK-" + u.feature, Title = FlowUnlock.Title(u), Data = u.feature };
        }

        public override IEnumerator Setup(QAContext ctx) { yield break; }   // every level has its own start state

        public override IEnumerator Run(QAContext ctx)
        {
            var feature = ctx.Data as string;
            if (feature == null) throw new InvalidOperationException("no Feature unlocks in the expected results (unlock_flow)");
            var spec = QASpecs.Unlocks;
            List<ValUnlockRow> rows = null;
            yield return FlowUnlock.Run(ctx, feature, spec, planted: false, done: r => rows = r);
            FlowUnlock.Decide(ctx, rows, spec.unlocks.First(u => u.feature == feature));
        }
    }

    [QATest("FLOW-UNLOCK-901", "Self-check: a wrong unlock level, planted on purpose, is caught", TimeoutSec = 180f, ExpectedResult = "FAIL")]
    public sealed class FlowUnlockControl : QATestCase
    {
        public override IEnumerator Setup(QAContext ctx) { yield break; }

        public override IEnumerator Run(QAContext ctx)
        {
            var play = QAGame.Play ?? throw new QASkipException("this game's adapter gives no level play (ILevelPlay)");
            var probe = QAUnlockMonitor.Probe ?? throw new QASkipException("this game's adapter gives no unlock probe");
            var spec = QASpecs.Unlocks ?? throw new InvalidOperationException("no Feature unlocks in the expected results");
            // rows read when a level opens, that change at their level; the first one judged (a skipped one, e.g. a banner
            // with ads off, proves nothing) is the control
            // step 4 (owner 2026-10-13): never a row whose own test failed in this run: there the expected level is not the
            // game's, so "one level higher" can be the game's real level and the planted mistake is no mistake (the owner set
            // the hint booster to 2, the plant made it 3 = the game's, and the control passed). Rows that passed come first.
            var own = (ctx.Run?.tests ?? new List<TestRecord>()).Where(t => t.expectedResult == null && t.id != null && t.id.StartsWith("FLOW-UNLOCK-", StringComparison.Ordinal))
                .GroupBy(t => t.id).ToDictionary(g => g.Key, g => g.Last().result);
            string OwnResult(UnlockSpec u) => own.TryGetValue("FLOW-UNLOCK-" + u.feature, out var r) ? r : null;
            var candidates = spec.unlocks.Where(u => u.before != u.after && u.unlockLevel >= 1 && FlowUnlock.CheckpointOf(probe, u.feature, play.GameplayScreen) == "gameplay.enter")
                .Where(u => OwnResult(u) == null || OwnResult(u) == "PASS").OrderBy(u => OwnResult(u) == "PASS" ? 0 : 1).Take(3).ToList();
            var leftOut = spec.unlocks.Where(u => OwnResult(u) != null && OwnResult(u) != "PASS" && OwnResult(u) != "SKIPPED").Select(u => u.feature).ToList();
            if (leftOut.Count > 0) QALog.Info("flow", $"FLOW-UNLOCK-901: not planted on {string.Join(", ", leftOut)} (its own test did not pass in this run)");
            foreach (var u in candidates)
            {
                // the planted row expects its "before" state at the real unlock level, where the game shows "after"
                var planted = FlowUnlock.PlantLevel(spec, u.feature);
                ctx.Step($"planted: {QAWords.Feature(u.feature)} expected from level {u.unlockLevel + 1} (the game's is {u.unlockLevel}); judged at level {u.unlockLevel}");
                List<ValUnlockRow> rows = null;
                yield return FlowUnlock.Run(ctx, u.feature, planted, planted: true, done: r => rows = r, onlyLevel: u.unlockLevel);
                if (rows.Any(r => r.verdict == "PASS" || r.verdict == "FAIL")) { FlowUnlock.Decide(ctx, rows, planted.unlocks.First(x => x.feature == u.feature)); yield break; }
                QALog.Info("flow", $"FLOW-UNLOCK-901: {u.feature} was not judged ({string.Join("; ", rows.Select(FlowUnlock.Says))}); trying the next row");
            }
            throw new QASkipException("no Feature-unlocks row could be judged for the control");
        }
    }
}
