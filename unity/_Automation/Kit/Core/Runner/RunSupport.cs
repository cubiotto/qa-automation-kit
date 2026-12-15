using System;
using UnityEngine;

namespace QA.Automation
{
    /// Keeps the screen on while a run is active and puts the previous setting back afterwards (WP-05). The game
    /// never sets Screen.sleepTimeout itself (grep 2026-09-28), so the value restored is the one it had before.
    public static class QAKeepAwake
    {
        const string Module = "awake";
        public static bool Active { get; private set; }
        public static int Saved { get; private set; } = int.MinValue;

        public static void Begin()
        {
            if (Active) return;
            Saved = Screen.sleepTimeout;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            Active = true;
            QALog.Info(Module, $"screen kept awake for the run (was {Describe(Saved)})");
        }

        public static void End()
        {
            if (!Active) return;
            Screen.sleepTimeout = Saved;
            Active = false;
            QALog.Info(Module, $"sleep timeout restored to {Describe(Saved)} (now {Describe(Screen.sleepTimeout)})");
        }

        public static string Describe(int v) => v == SleepTimeout.NeverSleep ? "never sleep" : v == SleepTimeout.SystemSetting ? "system setting" : v + " s";
    }

    /// The current screen, for qa.screen and trace mode. The game adapter sets Provider (WP-05: the visible-on-top
    /// UI controller types; WP-06 maps them to screen ids, KB section 5).
    public static class QAScreens
    {
        public static Func<string> Provider;

        public static string Current()
        {
            if (Provider == null) return "(no screen provider: game adapter not active)";
            try { return Provider() ?? "(game UI not ready)"; }
            catch (Exception e) { return "(screen provider failed: " + e.Message + ")"; }
        }
    }
}
