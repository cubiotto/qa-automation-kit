using System;
using System.Collections.Generic;
using System.Linq;

namespace QA.Automation
{
    /// test_settings (WP-AUTO step 4b-a, D-076, SIGNATURE_INDEX section 18): the run's own settings, edited by testers on the
    /// QA Tool, the phone and the sheet like any expected result (D-058). Never read from the game (D-037).
    public sealed class TestSettingsSpec
    {
        public string schema, game, spec, source; public int revision; public string editedBy, editedUtc;
        public TestSettingsValues settings = new TestSettingsValues();
        public List<TestOff> off = new List<TestOff>();
    }
    /// Null = the tool's default.
    public sealed class TestSettingsValues { public int? levelsFrom, levelsTo, awaySec, levelOpenSec, winPopupSec, stepEventSec; }
    /// A test switched off: a test id (TRK-TC-S6-booster), a template id for all its cases (TRK-TC, LVL-PLAY), or a set id
    /// (LVL) that only Run all reads.
    public sealed class TestOff { public string test, title, note, source, row; }

    /// What the suites and the runner read. Defaults when the spec is absent, a value is empty, or out of range (a bad
    /// value is logged once and the default used: a typo must not stop a run).
    public static class QARunSettings
    {
        public const float DefaultAwaySec = 5f, DefaultWaitSec = 15f;
        const string Module = "settings";

        /// SELF tests set their own (null puts the phone's back).
        internal static TestSettingsSpec Override;
        static TestSettingsSpec Spec => Override ?? QASpecs.TestSettings;

        public static int? LevelsFrom => Check(Spec?.settings?.levelsFrom, 1, 9999, "levelsFrom");
        public static int? LevelsTo => Check(Spec?.settings?.levelsTo, 1, 9999, "levelsTo");
        public static float AwaySec => Check(Spec?.settings?.awaySec, 1, 120, "awaySec") ?? DefaultAwaySec;
        public static float LevelOpenSec => Check(Spec?.settings?.levelOpenSec, 3, 300, "levelOpenSec") ?? DefaultWaitSec;
        public static float WinPopupSec => Check(Spec?.settings?.winPopupSec, 3, 300, "winPopupSec") ?? DefaultWaitSec;
        public static float StepEventSec => Check(Spec?.settings?.stepEventSec, 3, 300, "stepEventSec") ?? DefaultWaitSec;

        /// The levels a run plays: the Levels list, cut to the settings' from–to when they are set.
        public static List<int> CutLevels(List<int> levels)
        {
            var from = LevelsFrom; var to = LevelsTo;
            if (from == null && to == null) return levels;
            return levels.Where(n => (from == null || n >= from) && (to == null || n <= to)).ToList();
        }

        /// The reason a test is switched off, or null. A self-check (a negative control) is never switched off, and a set
        /// id (no dash: LVL) only matters to Run all on the PC.
        public static string OffReason(string testId, bool isControl)
        {
            if (isControl || string.IsNullOrEmpty(testId)) return null;
            var hit = (Spec?.off ?? new List<TestOff>()).FirstOrDefault(o => o != null && !string.IsNullOrEmpty(o.test) && o.test.Contains("-") &&
                (testId == o.test || testId.StartsWith(o.test + "-", StringComparison.Ordinal)));
            if (hit == null) return null;
            return "turned off in Test settings" + (hit.test != testId ? $" ({hit.test})" : "") + (string.IsNullOrEmpty(hit.note) ? "" : ": " + hit.note);
        }

        /// One line for the run's log: what differs from the defaults.
        public static string Describe()
        {
            var s = Spec?.settings; var parts = new List<string>();
            if (LevelsFrom != null || LevelsTo != null) parts.Add($"levels {LevelsFrom?.ToString() ?? "first"}–{LevelsTo?.ToString() ?? "last"}");
            if (s?.awaySec != null) parts.Add($"away {AwaySec:0} s");
            if (s?.levelOpenSec != null) parts.Add($"level opens within {LevelOpenSec:0} s");
            if (s?.winPopupSec != null) parts.Add($"win popup within {WinPopupSec:0} s");
            if (s?.stepEventSec != null) parts.Add($"step event within {StepEventSec:0} s");
            var off = (Spec?.off ?? new List<TestOff>()).Where(o => !string.IsNullOrEmpty(o?.test)).Select(o => o.test).ToList();
            if (off.Count > 0) parts.Add("switched off: " + string.Join(", ", off));
            return parts.Count == 0 ? "Test settings: the defaults" : "Test settings: " + string.Join(" · ", parts);
        }

        static readonly HashSet<string> s_warned = new HashSet<string>();
        static int? Check(int? v, int min, int max, string key)
        {
            if (v == null) return null;
            if (v >= min && v <= max) return v;
            if (s_warned.Add(key + v)) QALog.Warn(Module, $"Test settings: {key} = {v} is outside {min}–{max}; the default is used");
            return null;
        }
    }
}
