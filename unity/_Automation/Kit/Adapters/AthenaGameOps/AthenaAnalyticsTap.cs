#if QA_AUTOMATION && QA_ATHENA_GAMEOPS   // kit 0.2.0: only in a game that has Athena GameOps (QABuildProfiles.SdkAdapters)
using System;
using AthenaApp = global::Athena.GameOps.AthenaApp;
using UnityEngine;

namespace QA.Automation.Athena
{
    /// Registers the two RecorderAgents with Athena's AnalyticsManager (public AddAgent, hook rung 1) and runs the
    /// probe self-test: one 'qa_probe_selftest' event must come back through the recorder (RULES R8). Shared by every
    /// Athena game. Events sent before registration (during the first scene's Awake) are not seen: see KB 11.3.
    public static class AthenaAnalyticsTap
    {
        public const string SelfTestEvent = "qa_probe_selftest";
        public static string ExpectedFirebaseProject => QAEnvironment.Expected.FirebaseProjectId;   // the game map's env.firebaseProject (D-068)
        const string Module = "events";

        public static bool Installed { get; private set; }
        public static float InstalledAt { get; private set; }
        public static string SelfTest { get; private set; } = "not run";
        static bool s_selfTestSent;
        static RecorderAgent s_firebaseRecorder;
        static int s_selfTestMark;

        /// Idempotent; call until it returns true. Returns false while AthenaApp isn't initialised yet.
        public static bool TryInstall(IEventSink sink)
        {
            if (Installed) return true;
            var app = AthenaApp.Instance;
            if (app == null || app.AnalyticsManager == null) return false;
            s_firebaseRecorder = new RecorderAgent(false, sink);
            app.AnalyticsManager.AddAgent(s_firebaseRecorder);
            app.AnalyticsManager.AddAgent(new RecorderAgent(true, sink));
            Installed = true;
            InstalledAt = Time.realtimeSinceStartup;
            QALog.Info(Module, $"recorders installed at t={QALog.Num(InstalledAt)}s (firebase-path + ua)");
            return true;
        }

        /// Live Validator self-test (RULES R15.11): hands an event to our own Firebase-path recorder, so it goes through
        /// the same conversion as a game event. It is not given to AnalyticsManager, so no agent of the game sees it and
        /// nothing is sent to Firebase or Adjust. False while the recorders aren't installed.
        public static bool Plant(string name, System.Collections.Generic.Dictionary<string, object> parameters)
        {
            if (!Installed || s_firebaseRecorder == null) return false;
            s_firebaseRecorder.LogEventWithParameters(name, parameters);
            return true;
        }

        /// Sends the self-test event once Firebase is ready and is the Dev project, then waits for it in the probe.
        /// Returns null while pending, a detail on success; throws on failure.
        public static string RunSelfTest(EventProbe probe)
        {
            if (!Installed) return null;
            var app = AthenaApp.Instance;
            if (!s_selfTestSent)
            {
                if (!app.IsFirebaseReady) return null;
                var project = Firebase.FirebaseApp.DefaultInstance?.Options?.ProjectId ?? "";
                if (project != ExpectedFirebaseProject)
                    throw new Exception($"Firebase project is '{project}', expected '{ExpectedFirebaseProject}': self-test event not sent (RULES R4.2)");
                s_selfTestMark = probe.Mark();
                app.AnalyticsManager.TrackEvent(SelfTestEvent);            // Firebase path only (allAgents: false)
                s_selfTestSent = true;
                QALog.Info(Module, $"self-test event '{SelfTestEvent}' sent (Firebase project {project})");
                return null;
            }
            foreach (var e in probe.Since(s_selfTestMark))
                if (e.Name == SelfTestEvent)
                {
                    SelfTest = $"'{SelfTestEvent}' came back via [{e.Agent}] as #{e.Seq}";
                    return SelfTest + $"; Firebase project {ExpectedFirebaseProject}";
                }
            return null;
        }
    }
}
#endif
