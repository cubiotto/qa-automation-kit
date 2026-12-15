using System.Collections;

namespace QA.Automation.SelfSuite
{
    // WP-UX self-tests (RULES R8.2): the plain-words layer must not change a rule. Every rule of the vocabulary goes
    // through the picker (Parse, then Compose) and comes back the same; its short phrase and sentence are fixed here.

    static class UxCases
    {
        // rule, kind, short phrase, sentence
        public static readonly string[][] Rules =
        {
            new[] { "any", "Any", "Any value", "Any value is fine." },
            new[] { "ignore", "NotChecked", "Not checked", "Not checked: listed as not covered." },
            new[] { "absent", "NotSent", "Not sent", "Must not be sent." },
            new[] { "uuid", "UniqueId", "A unique ID", "Must be a unique ID (UUID)." },
            new[] { "json", "Json", "JSON text", "Must be JSON text." },
            new[] { "=classic", "Exactly", "Exactly “classic”", "Must be exactly “classic”." },
            new[] { "=out of lives", "Exactly", "Exactly “out of lives”", "Must be exactly “out of lives”." },
            new[] { "!=x", "Except", "Anything except “x”", "Must not be “x”." },
            new[] { "in:-1|0|1", "OneOf", "One of -1, 0, 1", "Must be -1, 0 or 1." },
            new[] { "in:chapter reward|rewarded ads|gameplay", "OneOf", "One of chapter reward, rewarded ads, gameplay", "Must be chapter reward, rewarded ads or gameplay." },
            new[] { "range:1..60", "Between", "Between 1 and 60", "Must be between 1 and 60." },
            new[] { "range:0..", "Between", "0 or more", "Must be 0 or more." },
            new[] { "range:..5", "Between", "5 or less", "Must be 5 or less." },
            new[] { "regex:^[0-9]+$", "Pattern", "Digits only", "Must be digits only." },
            new[] { "regex:^lv_\\d+$", "Pattern", "Matches a pattern", "Must match the pattern ^lv_\\d+$." },
            new[] { "=state.level", "SameAsGame", "Same as the game's level", "Must be the level shown in the game at that moment." },
            new[] { "=event(game_start@1).ID", "SameAsEvent", "Same as game_start (step 1) ID", "Must be the same as ID of game_start in step 1." },
            new[] { "=event(game_start).level_id", "SameAsEvent", "Same as game_start level_id", "Must be the same as level_id of the last game_start." },
            new[] { "!=event(game_start@1).ID", "DifferentFromEvent", "Different from game_start (step 1) ID", "Must differ from ID of game_start in step 1." },
            new[] { "=elapsed(1,2)~2", "TimeBetween", "Seconds from step 1 to step 2 (±2)", "Must be the seconds between step 1 and step 2, give or take 2." },
            new[] { "=elapsed(1,2)", "TimeBetween", "Seconds from step 1 to step 2", "Must be the seconds between step 1 and step 2." },
        };
    }

    [QATest("SELF-UX-001", "Every rule kind survives the rule picker and reads in plain words", NeedsEnvironment = false)]
    public sealed class RulePickerRoundTrip : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step($"{UxCases.Rules.Length} rules: parse, compose, short phrase, sentence");
            foreach (var c in UxCases.Rules)
            {
                var choice = RuleKinds.Parse(c[0]);
                ctx.Assert.Equal(c[1], choice.Kind.ToString(), $"kind of {c[0]}", "RuleKinds.Parse");
                ctx.Assert.Equal(c[0], RuleKinds.Compose(choice), $"{c[0]} after the picker", "SIGNATURE_INDEX 3.7: Compose(Parse(r)) == r");
                ctx.Assert.Equal(c[2], RuleKinds.Short(c[0]), $"short phrase of {c[0]}", "UX_AUDIT 3.6");
                ctx.Assert.Equal(c[3], RuleKinds.Sentence(c[0]), $"sentence of {c[0]}", "UX_AUDIT 3.6");
                ctx.Assert.True(RuleEvaluator.Check(RuleKinds.Compose(choice)) == null, $"{c[0]} still a valid rule", "RuleEvaluator.Check");
            }
            ctx.Step("words: verdicts, steps, start states, durations");
            ctx.Assert.Equal("Not checked this time", QAWords.Verdict("NOT SEEN"), "NOT SEEN", "UX_AUDIT 3.4");
            ctx.Assert.Equal("Extra", QAWords.Verdict("UNEXPECTED"), "UNEXPECTED", "UX_AUDIT 3.4");
            ctx.Assert.Equal("Win the level", QAWords.Step("level.win"), "level.win", "UX_AUDIT 3.3");
            ctx.Assert.Equal("a level played for the first time", QAWords.StartState("level_N_first_play"), "level_N_first_play", "UX_AUDIT 3.2");
            ctx.Assert.Equal("1 min 37 s", QAWords.Duration(97), "97 s", "UX_AUDIT 3.8");
            ctx.Assert.Equal("5 Oct 14:30", QAWords.When("20261005-143006_val_1.1.0"), "run id", "UX_AUDIT 3.7");
            ctx.Assert.Equal("Gameplay screen", QAWords.Screen("screen.gameplay"), "screen.gameplay", "UX_AUDIT 3.8");
            ctx.Step("a test-case step in a word: only a step whose events came is Done (WP-UX step 7)");
            ctx.Assert.Equal("Done", QAResultsViewer.StepWord(new ValStep { status = "done", closedHow = "all its expected events arrived" }).word, "step completed", "QAResultsViewer.StepWord");
            ctx.Assert.Equal("Not finished", QAResultsViewer.StepWord(new ValStep { status = "done", closedHow = "the session ended" }).word, "current step at Stop", "found on BlueStacks 2026-10-06");
            ctx.Assert.Equal("Not reached", QAResultsViewer.StepWord(new ValStep { status = "done", closedHow = "not reached: the session ended" }).word, "later step at Stop", "found on BlueStacks 2026-10-06");
            ctx.Assert.Equal("Skipped", QAResultsViewer.StepWord(new ValStep { status = "done", closedHow = "Next tapped" }).word, "Skip step on the bar", "UX_AUDIT 3.3");
            yield break;
        }
    }

    [QATest("SELF-UX-003", "The compact report groups checks without losing one (levels, value runs, Not checked lines)", NeedsEnvironment = false)]
    public sealed class CompactReportWords : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("levels as ranges");
            ctx.Assert.Equal("1–3, 5", QAWords.Levels(new[] { 3, 1, 2, 5, 2 }), "levels 1,2,3,5", "SIGNATURE_INDEX 3.7 (WP-UX step 9b)");
            ctx.Assert.Equal("2–3, 5–6", QAWords.Levels(new[] { 2, 3, 5, 6 }), "levels 2,3,5,6", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("4", QAWords.Levels(new[] { 4 }), "one level", "SIGNATURE_INDEX 3.7");
            ctx.Step("what a feature was, level by level");
            ctx.Assert.Equal("locked at 2 · usable at 3–5", QAWords.ValueRuns(new[] { (5, "usable"), (2, "locked"), (3, "usable"), (4, "usable"), (3, "usable") }), "booster runs", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("shown", QAWords.ValueRuns(new[] { (2, "shown"), (3, "shown") }), "one value", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("none at 2 · shown at 3 · none at 4", QAWords.ValueRuns(new[] { (2, "none"), (3, "shown"), (4, "none") }), "a value that comes back is a new run", "SIGNATURE_INDEX 3.7");
            ctx.Step("reasons: no timings, no code hints, what differed when the reason only repeats the values");
            ctx.Assert.Equal("the screen showed hidden", QAWords.UnlockReason("NOT SEEN", "code says shown, screen shows hidden · settled at 83.2 s", "shown", "shown", "hidden"), "repeat of the values", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("ads are off", QAWords.UnlockReason("SKIPPED", "ads are off (CheatMenuUI.IsAdOn)", "shown", "hidden", "hidden"), "code hint dropped", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("the screen showed locked", QAWords.UnlockReason("FAIL", "whatever", "usable", "usable", "locked"), "a failure says what differed", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("", QAWords.UnlockReason("PASS", "x", "a", "a", "a"), "passed: no reason", "SIGNATURE_INDEX 3.7");
            ctx.Step("kinds: a feature's label and tutorial are listed with it (owner 2026-10-07)");
            ctx.Assert.Equal("booster.hint", QAWords.FeatureBase("booster.hint.label"), "label", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("booster.hint", QAWords.FeatureBase("tut.booster_hint"), "booster tutorial", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("tut.first_gameplay", QAWords.FeatureBase("tut.first_gameplay"), "a tutorial of no feature", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("Boosters", QAWords.FeatureGroup("tut.booster_magnifier").name, "booster tutorial's kind", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("Ads", QAWords.FeatureGroup("ads.interstitial").name, "ads", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("Tutorials", QAWords.FeatureGroup("tut.first_gameplay").name, "other tutorials", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal(QAWords.FeatureGroup("popup.win").key, QAWords.FeatureGroup("screen.home").key, "popups and screens together", "SIGNATURE_INDEX 3.7");
            ctx.Assert.True(QAWords.FeatureGroup("booster.hint").order < QAWords.FeatureGroup("ads.banner").order, "Boosters before Ads", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("First gameplay tutorial", QAWords.Feature("tut.first_gameplay"), "tutorial name capitalised", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("Win popup", QAWords.Feature("popup.win"), "a popup feature reads as its screen (found on BlueStacks 2026-10-07)", "SIGNATURE_INDEX 3.7");
            ctx.Step("Not checked this time: events on one line, what to play, skipped features pointed to their rows");
            var lines = QAWords.NotSeenLines(new[] {
                "event a_event (free play: never sent in this session)", "event b_event (free play: never sent in this session)",
                "tutorial tut.x_feat: level 3 was not entered in this session",
                "unlock y.feat: no checkpoint judged it in this session (it unlocks at level 6)",
                "unlock z.feat: no checkpoint judged it in this session (it unlocks at level 3)",
                "unlock w.feat: no checkpoint judged it in this session" }, new[] { "z.feat" });
            ctx.Assert.Equal(5, lines.Count, "lines (2 events on one)", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("Events not sent: a_event, b_event", lines[0], "events line", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("X feat tutorial: play level 3 to check it", lines[1], "tutorial line", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("y.feat: play level 6 or later to check it", lines[2], "unlock line", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("z.feat: only skipped this time (see Feature unlocks)", lines[3], "skipped feature", "SIGNATURE_INDEX 3.7");
            ctx.Assert.Equal("w.feat: not reached in this check", lines[4], "old report without the level", "SIGNATURE_INDEX 3.7");
            yield break;
        }
    }

    [QATest("SELF-UX-903", "Control: a grouped level list that drops a level is caught", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class CompactReportControl : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("planted: levels 1 and 3 (2 was never checked) read as one range");
            ctx.Assert.Equal("1–3", QAWords.Levels(new[] { 1, 3 }), "levels 1,3", "planted: it is \"1, 3\", so this must fail");
            yield break;
        }
    }

    [QATest("SELF-UX-901", "Control: a rule the picker would change is caught", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class RulePickerControl : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("planted: a One of rule whose values are edited to drop one");
            var choice = RuleKinds.Parse("in:-1|0|1");
            choice.A = "0, 1";
            ctx.Assert.Equal("in:-1|0|1", RuleKinds.Compose(choice), "rule after the picker", "planted: the picker must give the same rule back");
            yield break;
        }
    }

    [QATest("SELF-UX-902", "Control: a step closed only because the session ended, reported as Done, is caught", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class StepWordControl : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("planted: the step the person was on when they tapped Stop");
            ctx.Assert.Equal("Done", QAResultsViewer.StepWord(new ValStep { status = "done", closedHow = "the session ended" }).word, "word of the step", "planted: it is Not finished, so this must fail");
            yield break;
        }
    }
}
