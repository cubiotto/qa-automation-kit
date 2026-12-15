#if QA_AUTOMATION
using System;
using System.IO;
using System.Linq;

namespace QA.Automation.UnitTests
{
    /// WP-AUTO step 5: the game's own automation folder (Assets/_Automation/<Game>, the one next to Kit), as
    /// QA.Automation.Editor.QAPaths finds it (that assembly is not referenced from here).
    public static class UnitPaths
    {
        const string Root = "Assets/_Automation";
        public static string GameRoot
        {
            get
            {
                var games = Directory.Exists(Root) ? Directory.GetDirectories(Root).Select(d => d.Replace(Path.DirectorySeparatorChar, '/')).Where(d => !d.EndsWith("/Kit", StringComparison.Ordinal)).ToList() : new System.Collections.Generic.List<string>();
                if (games.Count > 1) throw new InvalidOperationException($"[QA][paths] more than one game folder in {Root}: {string.Join(", ", games)}");
                return games.FirstOrDefault();
            }
        }
        public static string Specs => GameRoot + "/Configs/Specs";
        public static string Catalog => GameRoot + "/Configs/Catalog/event_catalog.json";
    }
}
#endif
