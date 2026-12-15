using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace QA.Automation.Editor
{
    /// RULES R0.7: automation code never reaches a store build. Read-only check; it fails the build when
    /// QA_AUTOMATION is combined with FIREBASE_PROD, or QA_AUTOMATION is set without CHEAT.
    /// Runs first (callbackOrder int.MinValue), before the game's own PreprocessBuildFirebase.
    public sealed class QABuildGuard : IPreprocessBuildWithReport
    {
        const string Tag = "[QA][guard]";
        public int callbackOrder => int.MinValue;

        public void OnPreprocessBuild(BuildReport report)
        {
            var defines = new HashSet<string>(CurrentDefines());
            // The editor assembly is compiled with the active profile's defines, like PreprocessBuildFirebase.
#if QA_AUTOMATION
            defines.Add("QA_AUTOMATION");
#endif
#if FIREBASE_PROD
            defines.Add("FIREBASE_PROD");
#endif
#if CHEAT
            defines.Add("CHEAT");
#endif
            var problems = Check(defines);
            if (problems.Count > 0)
                throw new BuildFailedException($"{Tag} build blocked (RULES R0.7): {string.Join("; ", problems)}. Defines: {string.Join(";", defines)}");
            Debug.Log($"{Tag} ok ({(defines.Contains("QA_AUTOMATION") ? "automation" : "plain")} build). Defines: {string.Join(";", defines)}");
        }

        public static List<string> Check(ICollection<string> defines)
        {
            var problems = new List<string>();
            if (!defines.Contains("QA_AUTOMATION")) return problems;
            if (defines.Contains("FIREBASE_PROD")) problems.Add("QA_AUTOMATION together with FIREBASE_PROD");
            if (!defines.Contains("CHEAT")) problems.Add("QA_AUTOMATION without CHEAT");
            return problems;
        }

        /// Negative controls (RULES R8): the guard must block the two forbidden combinations and pass the
        /// two QA profiles. Batchmode: -executeMethod QA.Automation.Editor.QABuildGuard.SelfTest (exit 1 on failure).
        [MenuItem("QA Automation/Debug/Build Guard Self-Test")]
        public static void SelfTest()
        {
            var cases = new (string name, string[] defines, bool mustBlock)[]
            {
                ("game store build", new[] { "USE_ADJUST", "ENABLE_FIREBASE", "USE_MAX_MEDIATION", "FIREBASE_PROD" }, false),
                ("QA-Baseline-Dev", new[] { "USE_ADJUST", "ENABLE_FIREBASE", "USE_MAX_MEDIATION", "FIREBASE_DEV" }, false),
                ("QA-Automation", new[] { "USE_ADJUST", "ENABLE_FIREBASE", "USE_MAX_MEDIATION", "FIREBASE_DEV", "CHEAT", "QA_AUTOMATION" }, false),
                ("automation on Prod", new[] { "ENABLE_FIREBASE", "FIREBASE_PROD", "CHEAT", "QA_AUTOMATION" }, true),
                ("automation without CHEAT", new[] { "ENABLE_FIREBASE", "FIREBASE_DEV", "QA_AUTOMATION" }, true),
            };
            var failures = 0;
            foreach (var c in cases)
            {
                var blocked = Check(c.defines).Count > 0;
                var ok = blocked == c.mustBlock;
                if (!ok) failures++;
                Debug.Log($"{Tag} self-test {(ok ? "PASS" : "FAIL")}: {c.name} → {(blocked ? "blocked" : "allowed")}");
            }
            Debug.Log($"{Tag} self-test {(failures == 0 ? "PASS" : "FAIL")} ({cases.Length - failures}/{cases.Length})");
            if (failures > 0 && Application.isBatchMode) EditorApplication.Exit(1);
        }

        internal static IEnumerable<string> CurrentDefines()
        {
            var active = BuildProfile.GetActiveBuildProfile();
            if (active != null) return QABuildProfiles.EffectiveDefines(active);
            return PlayerSettings.GetScriptingDefineSymbols(UnityEditor.Build.NamedBuildTarget.Android)
                .Split(';').Where(s => s.Length > 0);
        }
    }
}
