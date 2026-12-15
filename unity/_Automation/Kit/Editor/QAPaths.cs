using System;
using System.IO;
using System.Linq;

namespace QA.Automation.Editor
{
    /// WP-AUTO step 5: where a game's own automation parts are. The kit's generic code is in Assets/_Automation/Kit
    /// (installed and updated by the QA Tool, never edited in a game); the game's parts are in the one other folder under
    /// Assets/_Automation (Assets/_Automation/<Game>: its adapter, expected results, build profiles, unit bindings).
    public static class QAPaths
    {
        public const string Root = "Assets/_Automation";
        public const string KitFolder = Root + "/Kit";

        /// "Assets/_Automation/DinoDoku": the one folder next to Kit. Null when there is none yet (a kit just installed).
        public static string GameRoot
        {
            get
            {
                if (!Directory.Exists(Root)) return null;
                var games = Directory.GetDirectories(Root).Select(d => d.Replace('\\', '/')).Where(d => !d.EndsWith("/Kit", StringComparison.Ordinal)).ToList();
                if (games.Count > 1) throw new InvalidOperationException($"[QA][paths] more than one game folder in {Root}: {string.Join(", ", games)} (one game per Unity project)");
                return games.FirstOrDefault();
            }
        }

        /// The game's id, from its folder name (DinoDoku).
        public static string Game => GameRoot == null ? null : Path.GetFileName(GameRoot);
        public static string Specs => GameRoot + "/Configs/Specs";
        public static string Catalog => GameRoot + "/Configs/Catalog/event_catalog.json";
        public static string BakeRoot => GameRoot + "/Configs/Resources";
        public static string BuildProfiles => GameRoot + "/BuildProfiles";
        public static string Adapter => GameRoot + "/Adapter";
    }
}
