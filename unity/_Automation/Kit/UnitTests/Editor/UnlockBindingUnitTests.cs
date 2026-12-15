#if QA_AUTOMATION
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PropertyAttribute = NUnit.Framework.PropertyAttribute;
using QA.Automation.UnitTests.Scanner;
using UnityEngine;

namespace QA.Automation.UnitTests
{
    /// Edit Mode (WP-V4): the Live Validator's unlock probe and the Code Scanner read the same unlock_flow features
    /// through the same game constants, so the live checkpoints and the pre-build scan judge the same thing.
    public sealed class UnlockBindingUnitTests
    {
        static List<string> Problems(IEnumerable<UnlockSpec> unlocks)
        {
            var probe = GameBindingFinder.Find<IUnlockProbe>("unlock probe", "Assets/_Automation/<Game>/Adapter");   // kit 0.2.0: the game's own probe
            var scan = ActiveScanBindings.Current;
            var problems = new List<string>();
            foreach (var u in unlocks)
            {
                var b = scan.Unlock(u.feature);
                var constant = probe.Constant(u.feature);
                Debug.Log($"[QA][unit] {u.feature}: Validator probe {(probe.Features.Contains(u.feature) ? "reads it" : "doesn't read it")} via {constant ?? "(none)"}; Code Scanner via {b?.Constant ?? "(no binding)"}");
                if (!probe.Features.Contains(u.feature)) problems.Add($"{u.feature} ({u.row}): the Live Validator's probe doesn't read it");
                if (b == null) problems.Add($"{u.feature} ({u.row}): the Code Scanner has no binding");
                else if (constant != b.Constant) problems.Add($"{u.feature} ({u.row}): the probe's code state comes from {constant ?? "(none)"}, the scanner's from {b.Constant}");
                if (!string.IsNullOrEmpty(u.tutorial))
                {
                    if (!probe.Features.Contains(u.tutorial)) problems.Add($"{u.tutorial} ({u.row}): the probe doesn't read this tutorial");
                    if (b != null && string.IsNullOrEmpty(b.TutorialPrefKey)) problems.Add($"{u.tutorial} ({u.row}): the scanner has no tutorial flag for it");
                }
            }
            return problems;
        }

        [Test, Category("Edit")]
        [Property("Id", "UNIT-VAL-001"), Property("Expectation", "unlock_flow: every feature and tutorial")]
        public void ValidatorAndScannerBindTheSameFeatures()
        {
            var spec = UnitSpecs.Load<UnlockFlowSpec>("unlock_flow");
            var problems = Problems(spec.unlocks);
            Assert.IsEmpty(problems, $"unlock_flow r{UnitSpecs.Revision("unlock_flow")}: " + string.Join("; ", problems));
        }

        /// Negative control (R8.2): a planted feature that nothing reads must be caught.
        [Test, Category("Edit"), Category("QA.Control")]
        [Property("Id", "UNIT-VAL-901"), Property("Expectation", "planted: unlock_flow feature booster.planted")]
        public void ControlPlantedFeatureFails()
        {
            var spec = UnitSpecs.Load<UnlockFlowSpec>("unlock_flow");
            var planted = spec.unlocks.Concat(new[] { new UnlockSpec { feature = "booster.planted", unlockLevel = 7, before = "locked", after = "usable", row = "planted" } });
            var problems = Problems(planted);
            Assert.IsEmpty(problems, "planted: " + string.Join("; ", problems));
        }
    }
}
#endif
