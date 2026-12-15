#if QA_AUTOMATION && QA_ATHENA_GAMEOPS   // kit 0.2.0: only in a game that has Athena GameOps (QABuildProfiles.SdkAdapters)
using System;
using AthenaApp = global::Athena.GameOps.AthenaApp;

namespace QA.Automation.Athena
{
    /// Environment facts for EnvGuard (RULES R4.2), read the same way on every Athena game:
    ///  - Firebase project: Firebase.FirebaseApp.DefaultInstance.Options.ProjectId once Firebase is ready;
    ///  - Adjust environment: the game's own line "[Adjust] Environment: Sandbox|Production" (AthenaApp.cs:555);
    ///  - IAP receipt service: "[ReceiptAPI] Environment: Development|Production" (AthenaApp.cs:486).
    /// Each fact records the evidence it came from. Reading app_configs values directly is avoided (RULES R11).
    public static class AthenaEnvFacts
    {
        public const string AdjustLine = "[Adjust] Environment:";
        public const string ReceiptLine = "[ReceiptAPI] Environment:";

        public static void Install(Func<bool?> obfuscated)
        {
            LogProbe.Watch(AdjustLine, ReceiptLine);
            QAEnvironment.Provider = () => Read(obfuscated);
            QARunner.RegisterProbeCheck("events (L1 recorder)", () =>
            {
                var ok = AthenaAnalyticsTap.SelfTest.StartsWith("'" + AthenaAnalyticsTap.SelfTestEvent + "' came back", StringComparison.Ordinal);
                return new ProbeRecord { name = "events (L1 recorder)", selfTest = ok ? "PASS" : "FAIL", detail = AthenaAnalyticsTap.SelfTest };
            });
            QARunner.RegisterProbeCheck("ads (AthenaApp events)", () =>
            {
                var n = QAProbes.Ads.Count;
                var ok = AthenaAdEventsSource.Installed && n > 0;
                return new ProbeRecord { name = "ads (AthenaApp events)", selfTest = ok ? "PASS" : "FAIL",
                    detail = !AthenaAdEventsSource.Installed ? "not subscribed" : n > 0 ? $"observed {n} ad lifecycle event(s)" : "subscribed, but no ad event observed yet" };
            });
        }

        static EnvFacts Read(Func<bool?> obfuscated)
        {
            var f = new EnvFacts();
            var app = AthenaApp.Instance;
            if (app != null && app.IsFirebaseReady)
            {
                f.FirebaseProjectId = Firebase.FirebaseApp.DefaultInstance?.Options?.ProjectId;
                f.Evidence.Add("Firebase Options.ProjectId = " + f.FirebaseProjectId);
            }
            var adjust = LogProbe.Watched(AdjustLine);
            if (adjust != null) { f.AdjustSandbox = adjust.IndexOf("Sandbox", StringComparison.Ordinal) >= 0; f.Evidence.Add(adjust); }
            var receipt = LogProbe.Watched(ReceiptLine);
            if (receipt != null) { f.IapReceiptDev = receipt.IndexOf("Development", StringComparison.Ordinal) >= 0; f.Evidence.Add(receipt); }
            f.Obfuscated = obfuscated?.Invoke();
            return f;
        }
    }
}
#endif
