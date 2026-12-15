using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace QA.Automation
{
    public sealed class LogLine
    {
        public int Seq; public double T; public LogType Type; public string Message; public string Stack;
        public bool IsError => Type == LogType.Error || Type == LogType.Exception || Type == LogType.Assert;
        public string FirstLine => Message.Split('\n')[0];
    }

    /// Captures every Unity log line from BeforeSceneLoad on (RULES R8.3, R9). Thread-safe. Secrets are masked
    /// before anything is stored (RULES R4.7, R11), so log.txt and reports never contain them.
    public static class LogProbe
    {
        public const int Capacity = 6000;
        static readonly List<LogLine> s_lines = new List<LogLine>();
        static readonly object s_lock = new object();
        static readonly Stopwatch s_clock = Stopwatch.StartNew();
        static readonly Dictionary<string, string> s_watched = new Dictionary<string, string>();
        static int s_seq;
        static bool s_installed;

        static readonly Regex[] s_masks =
        {
            new Regex(@"(Initializing with key:\s*)\S+", RegexOptions.Compiled),      // AppLovin MAX SDK key
            new Regex(@"(Facebook AppId:\s*)\d+", RegexOptions.Compiled),              // game's Adjust/Meta log
            new Regex(@"()AIza[0-9A-Za-z_\-]{20,}", RegexOptions.Compiled),             // Google API keys
            new Regex(@"(app_token[""'=:\s]+)[A-Za-z0-9]{8,}", RegexOptions.Compiled),  // Adjust app token
        };

        public static double Now => s_clock.Elapsed.TotalSeconds;
        public static int Count { get { lock (s_lock) return s_seq; } }

        public static void Install()
        {
            if (s_installed) return;
            s_installed = true;
            Application.logMessageReceivedThreaded += OnLog;
        }

        /// Remembers the latest line starting with one of these prefixes (e.g. the game's environment lines).
        public static void Watch(params string[] prefixes)
        {
            lock (s_lock) foreach (var p in prefixes) if (!s_watched.ContainsKey(p)) s_watched[p] = null;
        }

        public static string Watched(string prefix) { lock (s_lock) return s_watched.TryGetValue(prefix, out var v) ? v : null; }

        public static string Mask(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            foreach (var r in s_masks) text = r.Replace(text, "$1<masked>");
            return text;
        }

        static void OnLog(string message, string stack, LogType type)
        {
            var masked = Mask(message ?? "");
            var line = new LogLine
            {
                T = Now, Type = type, Message = masked,
                Stack = (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) ? Mask(Trim(stack, 1200)) : null,
            };
            lock (s_lock)
            {
                line.Seq = ++s_seq;
                s_lines.Add(line);
                if (s_lines.Count > Capacity) s_lines.RemoveAt(0);
                if (s_watched.Count > 0)
                    foreach (var p in s_watched.Keys.ToList())
                        if (masked.StartsWith(p, StringComparison.Ordinal)) s_watched[p] = masked;
            }
        }

        static string Trim(string s, int n) => string.IsNullOrEmpty(s) || s.Length <= n ? s : s.Substring(0, n) + "...";

        public static IReadOnlyList<LogLine> Since(int seq) { lock (s_lock) return s_lines.Where(l => l.Seq > seq).ToList(); }
        public static IReadOnlyList<LogLine> Between(int fromExclusive, int toInclusive) { lock (s_lock) return s_lines.Where(l => l.Seq > fromExclusive && l.Seq <= toInclusive).ToList(); }
        public static IReadOnlyList<LogLine> Last(int n) { lock (s_lock) return s_lines.Skip(Math.Max(0, s_lines.Count - n)).ToList(); }
    }

    public sealed class AllowlistEntry { public string match; public string reason; }

    /// Benign errors the game logs as Error (KB section 13). Each entry states why (RULES R8.3). Replaced by the
    /// baked allowlist.json spec when one exists.
    public static class Allowlist
    {
        static List<AllowlistEntry> s_entries = new List<AllowlistEntry>
        {
            new AllowlistEntry { match = "Store initialized!", reason = "IAPManager.cs:67 logs a successful init as Error" },
            new AllowlistEntry { match = "Doku but marked X at:", reason = "GameManager.Booster.cs:111, a normal hint path" },
            new AllowlistEntry { match = "No hints available", reason = "GameManager.Booster.cs:71, normal when out of hints" },
            new AllowlistEntry { match = "Data empty!", reason = "OneSDKBridge.Tracking.cs ResetTimeStartGame on the first resume after a reset" },
            new AllowlistEntry { match = "===Level data empty!", reason = "OneSDKBridge.Tracking.cs TrackingGameEnd without start data" },
            new AllowlistEntry { match = "[QA][selftest] allowlisted planted error", reason = "SELF-LOG-002 negative control" },
        };

        public static IReadOnlyList<AllowlistEntry> Entries => s_entries;
        public static void Replace(IEnumerable<AllowlistEntry> entries) { s_entries = entries.ToList(); }

        public static AllowlistEntry Match(string message) =>
            s_entries.FirstOrDefault(e => !string.IsNullOrEmpty(e.match) && message.IndexOf(e.match, StringComparison.Ordinal) >= 0);
    }
}
