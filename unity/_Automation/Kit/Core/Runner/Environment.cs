using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace QA.Automation
{
    /// What the running build is connected to. The game adapter fills it (QAEnvironment.Provider); unknown
    /// values stay null and make the guard wait, then abort.
    public sealed class EnvFacts
    {
        public string FirebaseProjectId;
        public bool? AdjustSandbox;
        public bool? IapReceiptDev;
        public bool? Obfuscated;
        public string AdMode = "real";          // fake | real (the fake seam arrives in WP-10)
        public string IapMode = "real";
        public List<string> CaptureLayers = new List<string> { "L1" };
        public List<string> Evidence = new List<string>();   // the log lines / values each fact came from
    }

    public sealed class EnvExpectations
    {
        public string FirebaseProjectId;          // the game says it: game map env.firebaseProject, set by the adapter at boot (D-068)
        public bool? AdjustSandbox = true;        // kit 0.2.0: null = the game has no Adjust, not checked (the adapter sets it at boot)
        public bool? IapReceiptDev = true;        // kit 0.2.0: null = the game has no IAP receipt service, not checked
        public bool? Obfuscated;                  // kit 0.2.0: the game says it (game map env.obfuscated, set by the adapter at boot); null = not checked
    }

    public sealed class EnvCheck
    {
        public bool Ok => Problems.Count == 0 && Unknown.Count == 0;
        public List<string> Problems = new List<string>();
        public List<string> Unknown = new List<string>();
        public override string ToString() => Ok ? "ok" : string.Join("; ", Problems) + (Unknown.Count > 0 ? " unknown: " + string.Join(", ", Unknown) : "");
    }

    /// RULES R4.2: test traffic must not reach production. A run that needs the environment is ABORTED
    /// unless Firebase is the Dev project, Adjust is in sandbox and the IAP receipt service is dev.
    public static class EnvGuard
    {
        public static EnvCheck Check(EnvFacts f, EnvExpectations e)
        {
            var c = new EnvCheck();
            if (f == null) { c.Unknown.Add("environment provider"); return c; }
            if (string.IsNullOrEmpty(e.FirebaseProjectId)) c.Unknown.Add("the expected Firebase project (the game adapter sets it from the game map)");
            else if (string.IsNullOrEmpty(f.FirebaseProjectId)) c.Unknown.Add("Firebase project");
            else if (f.FirebaseProjectId != e.FirebaseProjectId) c.Problems.Add($"Firebase project is '{f.FirebaseProjectId}', expected '{e.FirebaseProjectId}'");
            // kit 0.2.0: an expectation set to null means the game has no such service (the adapter says so at boot): not checked
            if (e.AdjustSandbox == null) { }
            else if (f.AdjustSandbox == null) c.Unknown.Add("Adjust environment");
            else if (f.AdjustSandbox.Value != e.AdjustSandbox.Value) c.Problems.Add("Adjust is in production");
            if (e.IapReceiptDev == null) { }
            else if (f.IapReceiptDev == null) c.Unknown.Add("IAP receipt environment");
            else if (f.IapReceiptDev.Value != e.IapReceiptDev.Value) c.Problems.Add("IAP receipt service is production");
            return c;
        }
    }

    public static class QAEnvironment
    {
        public static Func<EnvFacts> Provider;
        public static EnvExpectations Expected = new EnvExpectations();
        public static EnvFacts Current() { try { return Provider?.Invoke(); } catch (Exception e) { QALog.Warn("env", "provider failed: " + e.Message); return null; } }
    }

    /// Device facts for reports (REPORT_FORMATS 2.3) and the emulator label (D-021).
    public static class DeviceFacts
    {
        public static bool IsEmulator(out string hint)
        {
            hint = null;
            var cpu = SystemInfo.processorType ?? "";
            if (cpu.IndexOf("x86", StringComparison.OrdinalIgnoreCase) >= 0) hint = "x86 CPU: " + cpu;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (File.Exists("/system/lib/libnb.so") || File.Exists("/system/lib64/libnb.so")) hint = (hint == null ? "" : hint + "; ") + "ARM translation (libnb.so)";
#endif
            return hint != null;
        }

        public static Dictionary<string, object> Describe()
        {
            var w = Screen.width; var h = Screen.height; var dpi = Screen.dpi > 0 ? Screen.dpi : 160f;
            var diagonal = Math.Sqrt(w * (double)w + h * (double)h) / dpi;
            var emulator = IsEmulator(out var hint);
            var sa = Screen.safeArea;
            return new Dictionary<string, object>
            {
                { "model", SystemInfo.deviceModel }, { "os", SystemInfo.operatingSystem },
                { "class", Application.isEditor ? "editor" : emulator ? "emulator" : diagonal >= 7.0 ? "tablet" : "phone" },
                { "emulator", emulator }, { "emulatorHint", hint },
                { "screen", new Dictionary<string, object> { { "w", w }, { "h", h }, { "dpi", Math.Round(dpi) },
                    { "aspect", Math.Round(Math.Max(w, h) / (double)Math.Min(w, h), 3) }, { "diagonalInch", Math.Round(diagonal, 1) },
                    { "safeArea", new[] { (int)sa.x, (int)sa.y, (int)sa.width, (int)sa.height } } } },
                { "ramMb", SystemInfo.systemMemorySize },
                { "locale", CultureInfo.CurrentCulture.Name }, { "timeZone", TimeZoneInfo.Local.Id },
                { "network", Application.internetReachability.ToString() },
                { "batteryPct", SystemInfo.batteryLevel < 0 ? -1 : (int)Math.Round(SystemInfo.batteryLevel * 100) },
            };
        }
    }
}
