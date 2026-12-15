using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace QA.Automation.Editor
{
    /// D-026: specs live outside any Resources folder so plain builds never contain QA data. For automation builds
    /// only, this copies Configs/Specs/*.json plus a generated test_manifest.json into
    /// Configs/Resources/QAConfigs/ before the build, and deletes the folder afterwards (also on the next editor
    /// load, if a failed build left it behind). The manifest lists every [QATest] id, so the device can detect
    /// stripped tests (TestRegistry.StrippingProblem), and stamps the build identity (RULES R4.5).
    public sealed class QASpecBaker : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        public static string SpecsFolder => QAPaths.Specs;                    // the game's folder (WP-AUTO step 5)
        public static string BakeRoot => QAPaths.BakeRoot;
        public static string BakeFolder => BakeRoot + "/QAConfigs";
        public static string CatalogFile => QAPaths.Catalog;                 // WP-PICK, D-064
        const string Tag = "[QA][bake]";

        public int callbackOrder => 100;                    // after the guard (int.MinValue)

        public void OnPreprocessBuild(BuildReport report)
        {
            Cleanup();
            var defines = QABuildGuard.CurrentDefines().ToList();
#if QA_AUTOMATION
            if (!defines.Contains("QA_AUTOMATION")) defines.Add("QA_AUTOMATION");
#endif
            if (!defines.Contains("QA_AUTOMATION")) { Debug.Log($"{Tag} plain build: no specs baked (D-026)"); return; }

            Directory.CreateDirectory(BakeFolder);
            int n = 0;
            if (Directory.Exists(SpecsFolder))
                foreach (var f in Directory.GetFiles(SpecsFolder, "*.json"))
                { File.Copy(f, Path.Combine(BakeFolder, Path.GetFileName(f)), true); n++; }
            // WP-PICK (D-064): the event catalog the code checks wrote, so the phone can list the events of the game code
            var catalog = File.Exists(CatalogFile);
            if (catalog) File.Copy(CatalogFile, Path.Combine(BakeFolder, "event_catalog.json"), true);
            else Debug.LogWarning($"{Tag} no {CatalogFile}: the phone can't list the events of the game code (run the code checks first)");

            var ids = DiscoverTestIds();
            var manifest = new Manifest
            {
                schema = "qa-spec/1.0", spec = "test_manifest", count = ids.Count, ids = ids,
                build = new Stamp
                {
                    profile = UnityEditor.Build.Profile.BuildProfile.GetActiveBuildProfile()?.name ?? "classic",
                    defines = defines, commit = Git("rev-parse --short HEAD"), unity = Application.unityVersion,
                    builtAtUtc = DateTime.UtcNow.ToString("o"), version = PlayerSettings.bundleVersion,
                    versionCode = PlayerSettings.Android.bundleVersionCode, bundleId = PlayerSettings.applicationIdentifier,
                },
            };
            File.WriteAllText(Path.Combine(BakeFolder, "test_manifest.json"), JsonUtility.ToJson(manifest, true));
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log($"{Tag} automation build: baked {n} spec(s) + test_manifest ({ids.Count} tests){(catalog ? " + event_catalog" : "")} into {BakeFolder}");
        }

        public void OnPostprocessBuild(BuildReport report) => Cleanup();

        [InitializeOnLoadMethod]
        static void CleanupOnLoad() => EditorApplication.delayCall += Cleanup;

        public static void Cleanup()
        {
            if (!AssetDatabase.IsValidFolder(BakeRoot) && !Directory.Exists(BakeRoot)) return;
            AssetDatabase.DeleteAsset(BakeRoot);
            if (Directory.Exists(BakeRoot)) Directory.Delete(BakeRoot, true);
            if (File.Exists(BakeRoot + ".meta")) File.Delete(BakeRoot + ".meta");
            AssetDatabase.Refresh();
            Debug.Log($"{Tag} removed {BakeRoot}");
        }

        /// [QATest] ids of every QATestCase in the editor's compiled assemblies (compiled with the active profile's
        /// defines, so the automation assemblies are loaded). Our own types, looked up by name (editor side only).
        static List<string> DiscoverTestIds()
        {
            var ids = new List<string>();
            var attrType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("QA.Automation.QATestAttribute")).FirstOrDefault(t => t != null);
            var baseType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("QA.Automation.QATestCase")).FirstOrDefault(t => t != null);
            if (attrType == null || baseType == null) { Debug.LogWarning($"{Tag} QA.Automation.Core not loaded in the editor: empty manifest"); return ids; }
            var idProp = attrType.GetProperty("Id");
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                foreach (var t in types)
                {
                    if (t.IsAbstract || !baseType.IsAssignableFrom(t)) continue;
                    var a = t.GetCustomAttribute(attrType);
                    if (a != null) ids.Add((string)idProp.GetValue(a));
                }
            }
            ids.Sort(StringComparer.Ordinal);
            return ids;
        }

        [Serializable] class Manifest { public string schema; public string spec; public int count; public List<string> ids; public Stamp build; }
        [Serializable] class Stamp { public string profile; public List<string> defines; public string commit; public string unity; public string builtAtUtc; public string version; public int versionCode; public string bundleId; }

        static string Git(string args)
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo("git", args) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(Application.dataPath) });
                var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return o.Trim();
            }
            catch { return "unknown"; }
        }
    }
}
