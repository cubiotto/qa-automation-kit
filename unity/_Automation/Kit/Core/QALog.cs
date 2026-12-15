using UnityEngine;

namespace QA.Automation
{
    /// Tagged logs: "[QA][module] message" (RULES R9). Filter logcat with: adb logcat -s Unity | findstr "[QA]"
    public static class QALog
    {
        public static void Info(string module, string message) => Debug.Log($"[QA][{module}] {message}");
        public static void Warn(string module, string message) => Debug.LogWarning($"[QA][{module}] {message}");
        public static void Error(string module, string message) => Debug.LogError($"[QA][{module}] {message}");

        /// Culture-independent number for logs and reports: devices may use a decimal comma (seen on BlueStacks),
        /// and parsers must not depend on it. Never change the app's culture instead (that would alter the game).
        public static string Num(double value, string format = "0.00") => value.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
    }
}
