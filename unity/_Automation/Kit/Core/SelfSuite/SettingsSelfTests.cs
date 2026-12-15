using System.Collections;
using System.Collections.Generic;
using System.Linq;
using QA.Automation.Suites.Levels;

namespace QA.Automation.SelfSuite
{
    // WP-AUTO step 4b-a self-tests (D-076, SIGNATURE_INDEX section 18): Test settings read from inline copies (never the
    // phone's), so they run in the Editor too.

    [QATest("SELF-SET-001", "Test settings: defaults, values, out of range, the levels a run plays, tests switched off (never a self-check)", NeedsEnvironment = false)]
    public sealed class SettingsCases : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            try
            {
                ctx.Step("no Test settings: the tool's defaults");
                QARunSettings.Override = new TestSettingsSpec();
                ctx.Assert.Equal(5f, QARunSettings.AwaySec, "away seconds", "D-076 default");
                ctx.Assert.Equal(15f, QARunSettings.LevelOpenSec, "a level opens within", "D-076 default");
                ctx.Assert.Equal(15f, QARunSettings.WinPopupSec, "the win popup within", "D-076 default");
                ctx.Assert.Equal(15f, QARunSettings.StepEventSec, "a step's event within", "D-076 default");
                ctx.Assert.Equal("Test settings: the defaults", QARunSettings.Describe(), "the run's log line", "QARunSettings.Describe");

                ctx.Step("values set; one out of range falls back to the default");
                QARunSettings.Override = new TestSettingsSpec { settings = new TestSettingsValues { awaySec = 8, levelOpenSec = 20, winPopupSec = 999, levelsFrom = 3, levelsTo = 5 } };
                ctx.Assert.Equal(8f, QARunSettings.AwaySec, "away seconds 8", "D-076");
                ctx.Assert.Equal(20f, QARunSettings.LevelOpenSec, "level opens within 20", "D-076");
                ctx.Assert.Equal(15f, QARunSettings.WinPopupSec, "999 is out of range (3–300): the default", "D-076");
                ctx.Assert.Equal(20f, LevelRun.OpenSec, "Every level reads it", "LevelRun.OpenSec");
                ctx.Assert.Equal(8f, QAOutside.AwaySec, "leaving the app reads it", "QAOutside.AwaySec");

                ctx.Step("the levels a run plays: the Levels list cut to from–to");
                var (levels, from) = LevelRun.Levels(new LevelSpec { range = new LevelRange { first = 1, last = 60 } }, 61);
                ctx.Assert.Equal("3 4 5", string.Join(" ", levels), "levels 3–5 of 1–60", "D-076 (1)");
                ctx.Assert.True(from.Contains("this run plays levels 3 to 5 (Test settings)"), "said where it comes from: " + from, "LevelRun.Levels");
                QARunSettings.Override = new TestSettingsSpec { settings = new TestSettingsValues { levelsFrom = 70 } };
                ctx.Assert.Equal(0, LevelRun.Levels(new LevelSpec { range = new LevelRange { first = 1, last = 60 } }, 61).levels.Count, "from 70 leaves none of 1–60", "D-076 (1)");

                ctx.Step("tests switched off: by id, by template, a set only for Run all, never a self-check");
                QARunSettings.Override = new TestSettingsSpec { off = new List<TestOff> {
                    new TestOff { test = "TRK-TC-S5-first-tutorial", note = "the tutorial is being redone" }, new TestOff { test = "LVL-PLAY" }, new TestOff { test = "FLOW" } } };
                ctx.Assert.Equal("turned off in Test settings: the tutorial is being redone", QARunSettings.OffReason("TRK-TC-S5-first-tutorial", false), "a test by its id", "D-076 (2)");
                ctx.Assert.Equal("turned off in Test settings (LVL-PLAY)", QARunSettings.OffReason("LVL-PLAY-007", false), "every case of a template", "D-076 (2)");
                ctx.Assert.True(QARunSettings.OffReason("LVL-PLAY-901", true) == null, "a self-check is never switched off", "D-076 (2)");
                ctx.Assert.True(QARunSettings.OffReason("FLOW-UNLOCK-booster.hint", false) == null, "a set id only matters to Run all", "D-076 (2)");
                ctx.Assert.True(QARunSettings.OffReason("TRK-TC-S50", false) == null, "TRK-TC-S5 is not a prefix of TRK-TC-S50 (whole parts only)", "QARunSettings.OffReason");
                ctx.Assert.True(QARunSettings.Describe().Contains("switched off: TRK-TC-S5-first-tutorial, LVL-PLAY, FLOW"), "the run's log line: " + QARunSettings.Describe(), "QARunSettings.Describe");

                ctx.Step("counts in the phone editor's words (seen on BlueStacks: \"1 tests switched off\", \"2 places to buys\")");
                ctx.Assert.Equal("1 test switched off", QAWords.CountOf(1, "Tests switched off"), "one switched off", "QAWords.CountOf");
                ctx.Assert.Equal("2 places to buy", QAWords.CountOf(2, "Places to buy"), "two places", "QAWords.CountOf");
                ctx.Assert.Equal("1 place to buy", QAWords.CountOf(1, "Places to buy"), "one place", "QAWords.CountOf");
                ctx.Assert.Equal("1 feature unlock", QAWords.CountOf(1, "Feature unlocks"), "one unlock", "QAWords.CountOf");
                ctx.Assert.Equal("1 special case", QAWords.CountOf(1, "Special cases"), "one special case", "QAWords.CountOf");

                ctx.Step("the phone editor checks the ranges as typed");
                var schema = SpecSchema.For("test_settings").Child("settings");
                ctx.Assert.True(SpecSchema.Check(schema.Field("awaySec"), "200") != null, "200 s away is refused: " + SpecSchema.Check(schema.Field("awaySec"), "200"), "SpecField.Max");
                ctx.Assert.True(SpecSchema.Check(schema.Field("awaySec"), "") == null && SpecSchema.Check(schema.Field("awaySec"), "10") == null, "empty and 10 are fine", "SpecField.Min/Max");
            }
            finally { QARunSettings.Override = null; }
            yield break;
        }
    }

    [QATest("SELF-SET-901", "Control: a test switched off in Test settings, asserted to run, is caught", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class SettingsControl : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            try
            {
                ctx.Step("planted: TRK-START-001 is switched off, and this asserts it still runs");
                QARunSettings.Override = new TestSettingsSpec { off = new List<TestOff> { new TestOff { test = "TRK-START-001" } } };
                ctx.Assert.True(QARunSettings.OffReason("TRK-START-001", false) == null, "TRK-START-001 runs", "planted: it is switched off, so this must fail");
            }
            finally { QARunSettings.Override = null; }
            yield break;
        }
    }
}
