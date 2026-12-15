using System.Collections.Generic;

namespace QA.Automation
{
    /// The game's proven bugs (RULES R2.2) on the phone: expectation id → finding id, from the game map's knownBugs
    /// (generated, set by the adapter at boot; D-074). The same table the Code Scanner and the unit tests use, so a check
    /// that fails on a proven bug is "Known bug" everywhere, never a new failure.
    public static class QAKnownBugs
    {
        static IReadOnlyDictionary<string, string> s_table = new Dictionary<string, string>();

        public static void Use(IReadOnlyDictionary<string, string> table) => s_table = table ?? new Dictionary<string, string>();
        public static int Count => s_table.Count;
        /// The table in use (SELF tests put theirs in, then this one back).
        public static IReadOnlyDictionary<string, string> Table => s_table;

        /// The finding an expectation fails on (e.g. "F-026"), or null.
        public static string Of(string expectationId) => expectationId != null && s_table.TryGetValue(expectationId, out var f) ? f : null;

        /// A tracking check's expectation id, named as the Code Scanner names it: a parameter rule of the event
        /// ("tracking_plan:param:game_over.context") or a test case's step ("tracking_plan:scenario:S4-home-resume/2/game_over.context").
        public static string IdOf(string scenarioId, string step, string eventName, ValCheck c)
        {
            if (c == null || string.IsNullOrEmpty(c.param) || c.param.StartsWith("(")) return null;
            if (c.origin == "spec") return $"tracking_plan:param:{eventName}.{c.param}";
            if (c.origin == "scenario" && scenarioId != null && step != null) return $"tracking_plan:scenario:{scenarioId}/{step}/{eventName}.{c.param}";
            return null;
        }

        public static string ForCheck(string scenarioId, string step, string eventName, ValCheck c) => Of(IdOf(scenarioId, step, eventName, c));
    }
}
