using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace QA.Automation.Tests
{
    /// Editor parity for WP-04 (RULES R1.4): runs the SELF suite in Play Mode through the real QARunner and
    /// requires a PASS run (every negative control turned red as expected). Run with
    /// tools/Invoke-EditorSelfTest.ps1 in the QA-Kit (Unity -runTests -testPlatform PlayMode). The game isn't booted
    /// in the test scene, so nothing reaches the game's services.
    public sealed class SelfSuitePlayModeTest
    {
        [UnityTest, Timeout(300000)]
        public IEnumerator SelfSuitePassesInPlayMode()
        {
            // The runner judges logged errors itself (RULES R8.3), and SELF-LOG-001/002 plant them on purpose;
            // NUnit's own "unhandled log message" failure would hide that result.
            LogAssert.ignoreFailingMessages = true;
            var runner = QARunner.Ensure();
            var deadline = Time.realtimeSinceStartup + 20f;
            while (QARunner.Instance == null && Time.realtimeSinceStartup < deadline) yield return null;

            Assert.IsTrue(runner.StartRun(new RunRequest { Suite = "SELF", Source = "editor" }), "runner refused to start");
            deadline = Time.realtimeSinceStartup + 240f;
            while ((runner.State != RunState.Idle || runner.LastRun == null) && Time.realtimeSinceStartup < deadline) yield return null;

            var run = runner.LastRun;
            Assert.IsNotNull(run, "no run finished within 240 s");
            var summary = Path.Combine(runner.LastRunFolder, "summary.md");
            Debug.Log("[QA][editor] SELF run folder: " + runner.LastRunFolder + "\n" + (File.Exists(summary) ? File.ReadAllText(summary) : "(no summary)"));
            var controls = run.tests.Where(t => t.expectedResult != null).ToList();
            Assert.IsTrue(controls.Count >= 8, $"expected at least 8 negative controls, found {controls.Count}");
            Assert.AreEqual("PASS", run.result, "SELF run result; failures: " + string.Join(" | ", run.tests.Where(t => (t.expectedResult == null && t.result == "FAIL") || (t.expectedResult != null && !t.controlMatched)).Select(t => $"{t.id}={t.result} {t.failure}")));
            foreach (var f in new[] { "report.json", "report.html", "summary.md", "log.txt", "events.jsonl" })
                Assert.IsTrue(File.Exists(Path.Combine(runner.LastRunFolder, f)), f + " written");
        }
    }
}
