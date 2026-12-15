using System.Collections;
using System.Linq;

namespace QA.Automation.Suites.Contract
{
    // WP-AUTO step 3a (D-068, SIGNATURE_INDEX section 14): the CONTRACT suite as templates. Written once in Core: no game
    // type, only the adapter's contracts, the expected results and the test environment the game map names. The same
    // tests run on any game that has an adapter. EXECUTION_PLAN section 4.1 lists what CONTRACT covers.

    [QATest("CONTRACT-ENV-001", "The test build talks to test services only (Firebase test project, Adjust sandbox, IAP receipt test server)", TimeoutSec = 90f)]
    public sealed class ContractEnvironment : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("read the build's environment");
            EnvFacts facts = null;
            yield return ctx.WaitUntil("the environment facts are known", () => (facts = QAEnvironment.Current()) != null && EnvGuard.Check(facts, QAEnvironment.Expected).Unknown.Count == 0, 60f);
            var check = EnvGuard.Check(facts, QAEnvironment.Expected);
            ctx.Assert.True(check.Ok, $"test environment ({check})", "RULES R4: CHEAT/automation builds use test services only; game map env.firebaseProject");
            // kit 0.2.0: obfuscation is the game's fact (game map env.obfuscated), not every game's
            var obfuscated = QAEnvironment.Expected.Obfuscated;
            if (obfuscated.HasValue)
                ctx.Assert.True(facts.Obfuscated == obfuscated.Value, obfuscated.Value ? "the build is obfuscated like the shipped game" : "the build is not obfuscated, like the shipped game", "game map env.obfuscated");
            else
                ctx.Step("obfuscation not checked: the game map does not say whether the shipped game is obfuscated (env.obfuscated)");
        }
    }

    [QATest("CONTRACT-ENV-901", "Self-check: a wrong Firebase project, planted on purpose, is caught", TimeoutSec = 90f, ExpectedResult = "FAIL")]
    public sealed class ContractEnvironmentControl : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("planted: the expected Firebase project is another one");
            EnvFacts facts = null;
            yield return ctx.WaitUntil("the environment facts are known", () => (facts = QAEnvironment.Current()) != null && !string.IsNullOrEmpty(facts.FirebaseProjectId), 60f);
            var planted = new EnvExpectations { FirebaseProjectId = "planted-wrong-project", AdjustSandbox = QAEnvironment.Expected.AdjustSandbox, IapReceiptDev = QAEnvironment.Expected.IapReceiptDev };
            var check = EnvGuard.Check(facts, planted);
            ctx.Assert.True(check.Ok, $"planted environment ({check})", "planted: it is not the build's project, so this must fail");
        }
    }

    [QATest("CONTRACT-PROBE-001", "Every boot self-check of the tool passed (names kept, JSON, test discovery, adapter, probes)", NeedsEnvironment = false, TimeoutSec = 150f)]
    public sealed class ContractProbes : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("wait for the boot self-checks");
            yield return ctx.WaitUntil("the boot self-checks have finished", () => QASelfCheck.Done, 120f);
            var bad = QASelfCheck.Results.Where(r => !r.Value.ok).Select(r => r.Key + ": " + r.Value.detail).ToList();
            ctx.Assert.True(QASelfCheck.Results.Count > 0, $"{QASelfCheck.Results.Count} boot self-checks ran", "QASelfCheck.RunAll");
            ctx.Assert.True(bad.Count == 0, bad.Count == 0 ? $"all {QASelfCheck.Results.Count} boot self-checks OK" : "failed: " + string.Join("; ", bad), "RULES R8: a probe proves it can fire");
        }
    }

    [QATest("CONTRACT-SCREEN-001", "The game's screen on top is one the game map knows", TimeoutSec = 90f)]
    public sealed class ContractScreens : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("wait for the game UI");
            yield return ctx.WaitUntil("a screen is on top", () => ctx.Game.Screens.CurrentScreen() != null, 60f);
            var known = ctx.Game.Screens.KnownScreens;
            var now = ctx.Game.Screens.CurrentScreen();
            ctx.Assert.True(known.Count > 0, $"the game map knows {known.Count} screens", "game map screens (generated)");
            ctx.Assert.True(known.Contains(now), $"the screen on top ({now}) is a known screen; {ctx.Game.Screens.Describe()}", "game map screens: an unmapped screen means the map is missing it");
            ctx.Screenshot("screen");
        }
    }

    [QATest("CONTRACT-SPEC-001", "The expected results load and every rule in them is valid", NeedsEnvironment = false, TimeoutSec = 30f)]
    public sealed class ContractSpecs : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("load the expected results");
            var plan = QASpecs.Tracking; var unlocks = QASpecs.Unlocks;
            ctx.Assert.True(plan != null && plan.events.Count > 0, $"tracking events load ({plan?.events.Count ?? 0} events, version {plan?.revision})", "Configs/Specs/tracking_plan.json or the phone's copy");
            ctx.Assert.True(unlocks != null && unlocks.unlocks.Count > 0, $"feature unlocks load ({unlocks?.unlocks.Count ?? 0}, version {unlocks?.revision})", "Configs/Specs/unlock_flow.json or the phone's copy");
            ctx.Step("check every rule");
            var badRules = plan.events.SelectMany(e => e.@params.Select(p => (what: e.name + "." + p.name, why: RuleEvaluator.Check(p.rule))))
                               .Where(x => x.why != null).Select(x => x.what + ": " + x.why).ToList();
            ctx.Assert.True(badRules.Count == 0, badRules.Count == 0 ? "every tracking rule is valid" : string.Join("; ", badRules), "RuleEvaluator.Check (SPEC_AUTHORING)");
            var badUnlocks = unlocks.unlocks.Where(u => u.unlockLevel < 1 || (u.untilLevel.HasValue && u.untilLevel < u.unlockLevel)).Select(u => u.feature).ToList();
            ctx.Assert.True(badUnlocks.Count == 0, badUnlocks.Count == 0 ? "every unlock has a level" : "no valid level: " + string.Join(", ", badUnlocks), "unlock_flow Unlock Level / Until Level");
            yield break;
        }
    }

    [QATest("CONTRACT-NONINV-001", "Left idle for 30 s, the tool changes nothing in the game's save", TimeoutSec = 120f)]
    public sealed class ContractIdleFootprint : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("capture the save");
            yield return ctx.WaitUntil("a screen is on top", () => ctx.Game.Screens.CurrentScreen() != null, 60f);
            var before = ctx.Game.State.Capture();
            ctx.Step("idle 30 s on " + ctx.Game.Screens.CurrentScreen());
            yield return ctx.Idle(30f);
            var after = ctx.Game.State.Capture();
            ctx.Assert.True(before == after, before == after ? "the save is the same after 30 s (" + ctx.Game.State.Describe(after) + ")" : "the save changed while idle", "RULES R0.8 / AC-1: the automation is non-invasive");
        }
    }
}
