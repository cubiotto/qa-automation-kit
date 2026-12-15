using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace QA.Automation.Editor
{
    /// Batchmode build of a QA Build Profile (EXECUTION_PLAN WP-01). Unity must be started with
    /// -activeBuildProfile <profile asset>, so editor scripts (the game's PreprocessBuildFirebase and our guard)
    /// compile with the profile's defines. Use tools/Build-QA.ps1 in the QA-Kit rather than calling this directly.
    ///   -executeMethod QA.Automation.Editor.QABuild.BuildFromCommandLine -qaProfile QA-Automation -qaOut <file.apk>
    public static class QABuild
    {
        const string Tag = "[QA][build]";

        public static void BuildFromCommandLine()
        {
            var name = Arg("-qaProfile") ?? throw new ArgumentException($"{Tag} -qaProfile missing");
            var output = Arg("-qaOut") ?? throw new ArgumentException($"{Tag} -qaOut missing");
            var report = Build(name, output);
            if (report.summary.result != BuildResult.Succeeded)
                EditorApplication.Exit(1);
        }

        public static BuildReport Build(string profileName, string apkPath)
        {
            var profile = QABuildProfiles.Load(profileName);
            if (BuildProfile.GetActiveBuildProfile() != profile)
                throw new InvalidOperationException($"{Tag} {profileName} is not the active profile; start Unity with -activeBuildProfile {QABuildProfiles.PathFor(profileName)}");

            EditorUserBuildSettings.buildAppBundle = false; // APK for sideloading (D-016)
            EditorUserBuildSettings.development = false;    // release-like build, obfuscated (R4.4)
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(apkPath)));

            var defines = QABuildProfiles.EffectiveDefines(profile);
            Debug.Log($"{Tag} building {profileName} → {apkPath}; defines {string.Join(";", defines)}");
            var sw = Stopwatch.StartNew();
            var report = BuildPipeline.BuildPlayer(new BuildPlayerWithProfileOptions
            {
                buildProfile = profile,
                locationPathName = apkPath,
                options = BuildOptions.None,
            });
            sw.Stop();

            var s = report.summary;
            Debug.Log($"{Tag} result {s.result}, {s.totalErrors} errors, {s.totalWarnings} warnings, {sw.Elapsed.TotalMinutes:0.0} min, {s.totalSize / (1024 * 1024)} MB");
            if (s.result == BuildResult.Succeeded)
                WriteBuildInfo(apkPath, profileName, defines, sw.Elapsed);
            return report;
        }

        static void WriteBuildInfo(string apkPath, string profileName, string[] defines, TimeSpan duration)
        {
            string sha;
            using (var f = File.OpenRead(apkPath))
            using (var h = SHA256.Create())
                sha = string.Concat(h.ComputeHash(f).Select(b => b.ToString("x2")));

            var info = new BuildInfo
            {
                profile = profileName,
                apk = Path.GetFileName(apkPath),
                sha256 = sha,
                bytes = new FileInfo(apkPath).Length,
                defines = defines,
                bundleId = PlayerSettings.applicationIdentifier,
                version = PlayerSettings.bundleVersion,
                versionCode = PlayerSettings.Android.bundleVersionCode,
                unity = Application.unityVersion,
                commit = Git("rev-parse --short HEAD"),
                dirtyGameFiles = Git("status --porcelain -- . :!Automation :!Assets/_Automation :!Assets/_Automation.meta")
                    .Split('\n').Where(l => l.Trim().Length > 0).Select(l => l.Trim()).ToArray(),
                builtAtUtc = DateTime.UtcNow.ToString("o"),
                minutes = Math.Round(duration.TotalMinutes, 1),
            };
            var path = Path.ChangeExtension(apkPath, ".build_info.json");
            File.WriteAllText(path, JsonUtility.ToJson(info, true));
            Debug.Log($"{Tag} wrote {path}");
        }

        [Serializable]
        class BuildInfo
        {
            public string profile, apk, sha256, bundleId, version, unity, commit, builtAtUtc;
            public long bytes;
            public int versionCode;
            public double minutes;
            public string[] defines, dirtyGameFiles;
        }

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        static string Git(string args)
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo("git", args)
                {
                    RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(Application.dataPath),
                });
                var o = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                return o.Trim();
            }
            catch (Exception e) { return "git unavailable: " + e.Message; }
        }
    }
}
