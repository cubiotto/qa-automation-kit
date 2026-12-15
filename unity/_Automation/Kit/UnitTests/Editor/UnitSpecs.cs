#if QA_AUTOMATION
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace QA.Automation.UnitTests
{
    /// Expectations for the unit tests (RULES R16.2, SIGNATURE_INDEX section 8): the committed qa-spec/1.0 files in
    /// Assets/_Automation/Configs/Specs, the same files and DTOs the Live Validator uses. They are frozen when saved
    /// (D-037): never read from a device copy or from the running game.
    public static class UnitSpecs
    {
        public static string Folder => Path.GetFullPath(UnitPaths.Specs);   // the game's folder (WP-AUTO step 5)

        public static string Text(string name)
        {
            var path = Path.Combine(Folder, name + ".json");
            if (!File.Exists(path)) throw new FileNotFoundException($"spec {name} not found at {path}: this game has no expected results for it yet (fill the sheet from the kit's templates, then Sync-Specs.ps1; qa-onboard stage S4)");
            return File.ReadAllText(path);
        }

        public static T Load<T>(string name) where T : class => JsonConvert.DeserializeObject<T>(Text(name));

        public static int Revision(string name) => (int?)JObject.Parse(Text(name))["revision"] ?? 0;

        /// How a test case names the expectation it checks (R16.6), e.g. "unlock_flow r0 Unlock_flow!A2".
        public static string Name(string spec, string row) => $"{spec} r{Revision(spec)} {row}";
    }
}
#endif
