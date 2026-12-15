using System;
using UnityEngine.Scripting;

namespace QA.Automation
{
    public enum Tier { T1, T2, T3 }
    public enum InputLevel { LApi, LInput }

    /// Marks a test class. Test identity comes from these strings, never from member names, because Beebyte
    /// renames the classes in Assembly-CSharp (RULES R3.3, R5). Derives from PreserveAttribute so IL2CPP
    /// stripping keeps every marked class (checked by spike S4: CONTRACT-SPIKE-001/002).
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class QATestAttribute : PreserveAttribute
    {
        public QATestAttribute(string id, string title)
        {
            Id = id;
            Title = title;
            var dash = id.IndexOf('-');
            Suite = dash > 0 ? id.Substring(0, dash) : id;
        }

        public string Id { get; }
        public string Title { get; }
        public string Suite { get; }
        public Tier Tier { get; set; } = Tier.T1;
        public InputLevel Input { get; set; } = InputLevel.LApi;
        public string Fixture { get; set; }
        public string KnownIssue { get; set; }
        /// Negative controls only (RULES R8.2): the result this test must produce, e.g. "FAIL". The run counts
        /// it as correct when the actual result matches.
        public string ExpectedResult { get; set; }
        /// False for SDK self-tests that don't touch the game or its services: they may run before the
        /// environment guard, and in the Editor without the game booted.
        public bool NeedsEnvironment { get; set; } = true;
        /// The test kills or relaunches the app on purpose and continues after the relaunch (RunJournal).
        /// Any other test interrupted by a kill is recorded as FAIL, never silently re-run (RULES R7.7).
        public bool Relaunches { get; set; }
        /// A T3 test whose one outside step (leaving or closing the app) a person can do instead of the PC: it also runs
        /// in Assisted mode, and its record says T2 then (D-074).
        public bool PersonCanHelp { get; set; }
        /// Per-test deadline in unscaled seconds (Setup + Run).
        public float TimeoutSec { get; set; } = 600f;
        /// False when a failure's screen proves nothing (tracking events, D-070): no "failure" picture is taken.
        public bool FailurePicture { get; set; } = true;
    }
}
