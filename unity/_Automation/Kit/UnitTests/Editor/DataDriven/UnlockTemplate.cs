#if QA_AUTOMATION
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace QA.Automation.UnitTests.DataDriven
{
    /// Unlock template (WP-U2): every unlock_flow row is one case. The game's own function gives the state at each
    /// level from 1 to two past the row's last boundary; the expected state comes from the row (UnlockJudge.Expected,
    /// the Validator's own rule), plus the lock's label and the tutorial's level (shown at its level, once).
    public sealed class UnlockTemplate
    {
        const string Spec = "unlock_flow";
        static IUnitBindings B => ActiveUnitBindings.Current;
        static UnlockFlowSpec Load() => UnitSpecs.Load<UnlockFlowSpec>(Spec);

        public static IEnumerable<TestCaseData> Rows()
        {
            foreach (var u in Load().unlocks)
            {
                var why = B.UnlockNotRunnable(u.feature, out var testability);
                yield return why != null
                    ? UnitCases.NotRunnable("UNIT-UNL-001", Spec, u.row, u.feature, testability, why, u.feature)
                    : UnitCases.Case("UNIT-UNL-001", Spec, u.row, $"{u.feature} {u.before} until level {u.unlockLevel - 1} then {u.after}", B.KnownIssue("unlock_flow:" + u.feature), u.feature);
            }
        }

        /// Negative control (RULES R8.2): the first runnable row with its unlock level planted one higher must fail.
        public static IEnumerable<TestCaseData> Controls()
        {
            var u = Load().unlocks.FirstOrDefault(x => B.UnlockNotRunnable(x.feature, out _) == null);
            if (u != null) yield return UnitCases.Control("UNIT-UNL-901", $"unlock_flow {u.feature} unlockLevel {u.unlockLevel + 1}", u.feature);
        }

        [TestCaseSource(nameof(Rows))]
        public void UnlockRow(string feature) => Judge(Load().unlocks.First(u => u.feature == feature));

        [TestCaseSource(nameof(Controls))]
        public void Control(string feature)
        {
            var u = Load().unlocks.First(x => x.feature == feature);
            u.unlockLevel += 1;
            Judge(u);
        }

        static void Judge(UnlockSpec u)
        {
            var failures = new List<string>(); var notes = new List<string>();
            var src = UnitSpecs.Name(Spec, u.row);
            var last = System.Math.Max(u.unlockLevel, u.untilLevel ?? 0) + 2;
            var levels = Enumerable.Range(1, last).ToList();
            foreach (var f in B.Unlock(u.feature, levels))
            {
                var expected = UnlockJudge.Expected(u, f.Level);
                var (verdict, _) = UnlockJudge.Judge(expected, f.Code, null, null, false);
                if (verdict == "FAIL") failures.Add($"level {f.Level}: expected {expected} (source: {src}) but the game's function gave {f.Code} [{f.CodeHow}]");
                else notes.Add($"level {f.Level}: {f.Code} [{f.CodeHow}]");
                if (!string.IsNullOrEmpty(u.lockedLabel) && f.Code == "locked" && f.Label != u.lockedLabel)
                    failures.Add($"level {f.Level}: lock label expected '{u.lockedLabel}' (source: {src}) but was '{f.Label}'");
            }
            if (!string.IsNullOrEmpty(u.tutorial))
            {
                foreach (var level in levels)
                {
                    var shows = B.TutorialShows(u.tutorial, level, doneBefore: false);
                    if (shows == null) { notes.Add($"{u.tutorial}: no unit binding, not checked"); break; }
                    var expected = level == u.unlockLevel;
                    if (shows.Value != expected) failures.Add($"{u.tutorial} at level {level} (not done before): expected {(expected ? "shown" : "none")} (source: {src}, the tutorial's level is unlockLevel) but the game's check says {(shows.Value ? "shown" : "none")}");
                }
                var again = B.TutorialShows(u.tutorial, u.unlockLevel, doneBefore: true);
                if (again == true) failures.Add($"{u.tutorial} at level {u.unlockLevel} after it was done: expected none (source: {UnlockJudge.OnceSource}) but the game's check says shown");
                else if (again == false) notes.Add($"{u.tutorial}: shown at level {u.unlockLevel} only, and not again once done");
            }
            UnitCases.Judge($"{src} {u.feature}", failures, notes);
        }
    }
}
#endif
