using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace QA.Automation
{
    /// Event names built at runtime (WP-PICK, SIGNATURE_INDEX section 11): string.Format("retained_user_day_{0}", n)
    /// becomes the pattern "retained_user_day_{N}". The scanner, the device and the PC page use this one rule.
    public static class EventNames
    {
        static readonly Regex s_slot = new Regex(@"\{[A-Za-z0-9_]*\}", RegexOptions.CultureInvariant);
        static readonly Regex s_format = new Regex(@"\{\d+(,[^}]*)?(:[^}]*)?\}", RegexOptions.CultureInvariant);
        static readonly Dictionary<string, Regex> s_cache = new Dictionary<string, Regex>();

        public static bool IsPattern(string name) => name != null && s_slot.IsMatch(name);

        /// "retained_user_day_{0}" → "retained_user_day_{N}".
        public static string FromFormat(string format) => format == null ? null : s_format.Replace(format, "{N}");

        /// True when `actual` is a name the pattern stands for ({N} = letters or digits). A plain name matches itself.
        public static bool Matches(string pattern, string actual)
        {
            if (pattern == null || actual == null) return false;
            if (!IsPattern(pattern)) return pattern == actual;
            if (!s_cache.TryGetValue(pattern, out var re))
            {
                var sb = new StringBuilder("^"); int at = 0;
                foreach (Match m in s_slot.Matches(pattern)) { sb.Append(Regex.Escape(pattern.Substring(at, m.Index - at))).Append("[A-Za-z0-9]+"); at = m.Index + m.Length; }
                sb.Append(Regex.Escape(pattern.Substring(at))).Append('$');
                s_cache[pattern] = re = new Regex(sb.ToString(), RegexOptions.CultureInvariant);
            }
            return re.IsMatch(actual);
        }

        /// A Firebase event name, where a pattern's {N} counts as one letter.
        public static string Concrete(string name) => name == null ? null : s_slot.Replace(name, "1");
    }

    /// The event catalog (qa-event-catalog/1.0, D-063, D-064): every event the game code sends, as the Code Scanner reads
    /// it. Written by the code checks into Configs/Catalog, baked into automation builds. Not a spec: it holds no
    /// expectation, only what the code does, and a pick copies `prefill` into tracking_plan marked "check by hand".
    public sealed class EventCatalog
    {
        public string schema, game, gameCommit, tool;
        public List<CatalogEvent> events = new List<CatalogEvent>();

        /// The catalog entry for a name the game sent: exact first, then a pattern.
        public CatalogEvent Find(string actualName) =>
            events.FirstOrDefault(e => e.name == actualName) ?? events.FirstOrDefault(e => e.pattern && EventNames.Matches(e.name, actualName));

        /// The event goes to Adjust (the UA agent) only, so the Firebase-path recorder never sees it.
        public bool UaOnly(string actualName) => Find(actualName)?.destination == "adjust";
    }

    public sealed class CatalogEvent
    {
        public string name, status, why, destination;           // status: sent | no-caller | unused · destination: firebase | adjust | both
        public bool pattern;
        public List<CatalogSite> sites = new List<CatalogSite>();
        public List<CatalogParam> @params = new List<CatalogParam>();
        public JObject prefill;                                  // the tracking_plan event a pick adds

        public bool NeverSent => status == "no-caller" || status == "unused";
    }

    public sealed class CatalogSite { public string where, method, sink; public List<string> from = new List<string>(); }

    public sealed class CatalogParam
    {
        public string name, type, sent, where;                   // sent: always | sometimes
        public List<string> values = new List<string>();         // known values; empty = known only when the game runs
    }
}
