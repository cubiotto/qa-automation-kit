using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEngine;

namespace QA.Automation.Editor
{
    /// Creates and maintains the two QA-owned Build Profiles (spike S9, EXECUTION_PLAN WP-01).
    /// Each profile carries its own Player Settings override, so nothing is written to
    /// ProjectSettings/ProjectSettings.asset (RULES R0.1):
    ///   QA-Baseline-Dev : game defines with FIREBASE_DEV instead of FIREBASE_PROD, debug keystore.
    ///   QA-Automation   : the same plus the profile defines CHEAT and QA_AUTOMATION.
    /// Uses internal Unity 6000.4 Build Profile members by reflection. If a Unity upgrade renames them,
    /// this fails loudly; run "QA Automation/Debug/Dump Build Profile API" to see the new names.
    public static class QABuildProfiles
    {
        public static string Folder => QAPaths.BuildProfiles;               // the game's folder (WP-AUTO step 5)
        public const string BaselineName = "QA-Baseline-Dev";
        public const string AutomationName = "QA-Automation";
        public static string PathFor(string name) => $"{Folder}/{name}.asset";

        public const string ProdDefine = "FIREBASE_PROD";
        public const string DevDefine = "FIREBASE_DEV";
        public static readonly string[] AutomationDefines = { "CHEAT", "QA_AUTOMATION" };

        /// Kit 0.2.0 (SIGNATURE_INDEX section 24): a kit adapter for one SDK compiles only in a game that has that SDK. The
        /// automation profile gets its define when the SDK's marker type is in the game's compiled code. Add a row for a
        /// new SDK adapter (and put its files under #if QA_AUTOMATION && <define>).
        public static readonly (string Define, string MarkerType, string Name)[] SdkAdapters =
        {
            ("QA_ATHENA_GAMEOPS", "Athena.GameOps.AthenaApp", "Athena GameOps"),
        };

        /// The SDK adapter defines this game needs; logged "[QA][build] SDK adapters: ...".
        public static string[] SdkDefines()
        {
            var on = SdkAdapters.Where(s => FindGameType(s.MarkerType) != null).ToList();
            Debug.Log($"[QA][build] SDK adapters: {(on.Count == 0 ? "none (the game has no SDK the kit has an adapter for)" : string.Join(", ", on.Select(s => $"{s.Name} ({s.Define})")))}");
            return on.Select(s => s.Define).ToArray();
        }

        static Type FindGameType(string fullName)
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.GetName().Name.StartsWith("QA.Automation", StringComparison.Ordinal)) continue;
                try { var t = a.GetType(fullName, false); if (t != null) return t; } catch (Exception) { }
            }
            return null;
        }

        const string Tag = "[QA][build]";
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        [MenuItem("QA Automation/Build Profiles/Create or Update")]
        public static void CreateOrUpdate()
        {
            var gameDefines = ReadGlobalAndroidDefines();
            var devDefines = ToDevDefines(gameDefines);
            Debug.Log($"{Tag} game Android defines: {string.Join(";", gameDefines)}");
            Debug.Log($"{Tag} profile override defines: {string.Join(";", devDefines)}");

            Ensure(BaselineName, devDefines, new string[0]);
            Ensure(AutomationName, devDefines, AutomationDefines.Concat(SdkDefines()).ToArray());
            AssetDatabase.SaveAssets();
            // kit 0.2.0: which kit made these profiles; the tools make them again when the installed kit differs
            // (ProjectLib Update-QABuildProfiles). Builds/QA is the tools' own folder (git-ignored).
            const string stamp = "Assets/_Automation/Kit/kit.version.txt";
            Directory.CreateDirectory("Builds/QA");
            File.WriteAllText("Builds/QA/profiles-kit-version.txt", File.Exists(stamp) ? File.ReadAllText(stamp).Trim() : "?");
            Debug.Log($"{Tag} profiles ready in {Folder}");
        }

        /// Batchmode entry: -executeMethod QA.Automation.Editor.QABuildProfiles.CreateOrUpdateFromCommandLine
        public static void CreateOrUpdateFromCommandLine() => CreateOrUpdate();

        /// Makes the classic Android platform active again, so the Editor compiles without QA defines
        /// (needed before the plain-compile scan of R0.8 check 2).
        [MenuItem("QA Automation/Build Profiles/Activate classic Android")]
        public static void ActivateClassicAndroid()
        {
            var ctxType = typeof(BuildProfile).Assembly.GetType("UnityEditor.Build.Profile.BuildProfileContext", true);
            var ctx = ctxType.GetProperty("instance", Any).GetValue(null);
            var getClassic = ctxType.GetMethod("GetForClassicPlatform", Any, null,
                new[] { typeof(BuildTarget), typeof(StandaloneBuildSubtarget) }, null);
            var classic = (BuildProfile)getClassic.Invoke(ctx, new object[] { BuildTarget.Android, StandaloneBuildSubtarget.Default });
            if (classic == null) throw new InvalidOperationException($"{Tag} classic Android profile not found");
            BuildProfile.SetActiveBuildProfile(classic);
            // SetActiveBuildProfile(classic) is a no-op when the target platform doesn't change (Android ->
            // Android), so the custom profile stayed active (found in WP-02). Clear it on the context and save:
            // in batchmode the switch is otherwise lost at exit. activeProfile / Save are internal.
            ctxType.GetProperty("activeProfile", Any).SetValue(ctx, null);
            var save = ctxType.GetMethod("Save", Any, null, Type.EmptyTypes, null)
                       ?? throw new MissingMethodException($"{Tag} BuildProfileContext.Save not found (Unity API changed?)");
            save.Invoke(null, null);
            var pathNow = (string)ctxType.GetMethod("GetActiveBuildProfilePath", Any, null, Type.EmptyTypes, null)?.Invoke(null, null);
            if (!string.IsNullOrEmpty(pathNow) && pathNow.StartsWith(Folder))
                throw new InvalidOperationException($"{Tag} still active after switch: {pathNow}");
            Debug.Log($"{Tag} active profile: classic Android (saved; active path now '{pathNow}')");
        }

        public static void ActivateClassicAndroidFromCommandLine() => ActivateClassicAndroid();

        public static BuildProfile Load(string name)
        {
            var profile = AssetDatabase.LoadAssetAtPath<BuildProfile>(PathFor(name));
            if (profile == null) throw new FileNotFoundException($"{Tag} profile missing: {PathFor(name)}. Run CreateOrUpdate first.");
            return profile;
        }

        /// Effective defines of a profile: its Player Settings override (Android) plus its profile defines.
        public static string[] EffectiveDefines(BuildProfile profile)
        {
            var ps = (UnityEngine.Object)Prop(profile, "playerSettings");
            var baseDefines = ps != null ? ReadAndroidDefines(new SerializedObject(ps)) : ReadGlobalAndroidDefines();
            var extra = (string[])Prop(profile, "scriptingDefines") ?? new string[0];
            return baseDefines.Concat(extra).Distinct().ToArray();
        }

        static void Ensure(string name, string[] overrideDefines, string[] profileDefines)
        {
            var path = PathFor(name);
            var profile = AssetDatabase.LoadAssetAtPath<BuildProfile>(path);
            if (profile == null)
            {
                Directory.CreateDirectory(Folder);
                var utilType = typeof(BuildProfile).Assembly.GetType("UnityEditor.Build.Profile.BuildProfileModuleUtil", true);
                var platformId = (GUID)utilType.GetMethod("GetPlatformId", Any, null,
                        new[] { typeof(BuildTarget), typeof(StandaloneBuildSubtarget) }, null)
                    .Invoke(null, new object[] { BuildTarget.Android, StandaloneBuildSubtarget.Default });
                typeof(BuildProfile).GetMethod("CreateInstance", Any, null, new[] { typeof(GUID), typeof(string) }, null)
                    .Invoke(null, new object[] { platformId, path });
                AssetDatabase.ImportAsset(path);
                profile = AssetDatabase.LoadAssetAtPath<BuildProfile>(path);
                if (profile == null) throw new InvalidOperationException($"{Tag} could not create {path}");
                Debug.Log($"{Tag} created {path} (platform {platformId})");
            }

            // Always re-snapshot the game's global Player Settings, so the override is exactly
            // "game settings + our deltas" even if the project's settings changed since the last run.
            if ((bool)Call(profile, "HasSerializedPlayerSettings"))
                Call(profile, "RemovePlayerSettings", true);
            Call(profile, "CreatePlayerSettingsFromGlobal");
            Debug.Log($"{Tag} {name}: Player Settings override refreshed from global");

            var ps = (UnityEngine.Object)Prop(profile, "playerSettings");
            if (ps == null) throw new InvalidOperationException($"{Tag} {name}: no Player Settings override object");
            var so = new SerializedObject(ps);
            WriteAndroidDefines(so, overrideDefines);
            SetBool(so, "androidUseCustomKeystore", false); // debug keystore (D-016)
            SetString(so, "AndroidKeystoreName", "");
            SetString(so, "AndroidKeyaliasName", "");
            so.ApplyModifiedPropertiesWithoutUndo();
            Call(profile, "SerializePlayerSettings");

            SetProp(profile, "scriptingDefines", profileDefines);
            SetProp(profile, "hasScriptingDefines", profileDefines.Length > 0);
            EditorUtility.SetDirty(profile);
            Debug.Log($"{Tag} {name}: effective defines {string.Join(";", EffectiveDefines(profile))}; custom keystore off");
        }

        public static string[] ToDevDefines(IEnumerable<string> gameDefines)
        {
            var list = gameDefines.Where(d => d != ProdDefine && d != DevDefine).ToList();
            list.Add(DevDefine);
            return list.ToArray();
        }

        static string[] ReadGlobalAndroidDefines()
        {
            var global = (UnityEngine.Object)typeof(BuildProfile).GetMethod("GetGlobalPlayerSettings", Any).Invoke(null, null);
            return ReadAndroidDefines(new SerializedObject(global));
        }

        static string[] ReadAndroidDefines(SerializedObject playerSettings)
        {
            var entry = FindAndroidDefinesEntry(playerSettings, create: false);
            var raw = entry?.FindPropertyRelative("second").stringValue ?? "";
            return raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToArray();
        }

        static void WriteAndroidDefines(SerializedObject playerSettings, string[] defines)
        {
            FindAndroidDefinesEntry(playerSettings, create: true).FindPropertyRelative("second").stringValue = string.Join(";", defines);
        }

        static SerializedProperty FindAndroidDefinesEntry(SerializedObject so, bool create)
        {
            var map = so.FindProperty("scriptingDefineSymbols");
            if (map == null || !map.isArray) throw new InvalidOperationException($"{Tag} PlayerSettings.scriptingDefineSymbols not found");
            for (int i = 0; i < map.arraySize; i++)
            {
                var e = map.GetArrayElementAtIndex(i);
                if (e.FindPropertyRelative("first").stringValue == "Android") return e;
            }
            if (!create) return null;
            map.InsertArrayElementAtIndex(map.arraySize);
            var added = map.GetArrayElementAtIndex(map.arraySize - 1);
            added.FindPropertyRelative("first").stringValue = "Android";
            return added;
        }

        static void SetBool(SerializedObject so, string field, bool value)
        {
            var p = so.FindProperty(field) ?? throw new InvalidOperationException($"{Tag} PlayerSettings.{field} not found");
            p.boolValue = value;
        }

        static void SetString(SerializedObject so, string field, string value)
        {
            var p = so.FindProperty(field) ?? throw new InvalidOperationException($"{Tag} PlayerSettings.{field} not found");
            p.stringValue = value;
        }

        static object Call(object target, string method, params object[] args)
        {
            var m = target.GetType().GetMethod(method, Any, null, args.Select(a => a.GetType()).ToArray(), null)
                    ?? throw new MissingMethodException($"{Tag} BuildProfile.{method} not found (Unity API changed?)");
            return m.Invoke(target, args);
        }

        static object Prop(object target, string name)
        {
            var p = target.GetType().GetProperty(name, Any) ?? throw new MissingMemberException($"{Tag} BuildProfile.{name} not found");
            return p.GetValue(target);
        }

        static void SetProp(object target, string name, object value)
        {
            var p = target.GetType().GetProperty(name, Any) ?? throw new MissingMemberException($"{Tag} BuildProfile.{name} not found");
            p.SetValue(target, value);
        }
    }
}
