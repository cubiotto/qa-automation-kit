using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace QA.Automation
{
    /// Expected-result specs (RULES R15.4). Two layers, the device's own copy first:
    ///  - device: persistentDataPath/QAAutomation/Specs/<name>.json, written by the Live Validator's editor;
    ///  - baked: Resources/QAConfigs/<name>.json, copied into automation builds only (D-026). Missing in the Editor
    ///    unless a build is running.
    /// Save() increments "revision" and keeps the previous file in Specs/history/. The files are copied to the PC by
    /// hand (D-032, Pull-Specs.ps1) and committed as the next build's baked specs.
    /// WP-SYNC (D-058): the master is the PC's Configs/Specs. A device copy carries baseSha / baseRevision, the master
    /// it was made from; the PC tools compare fingerprints. Here only the stamps are read (no fingerprint is computed).
    public static class SpecStore
    {
        public const string Folder = "QAConfigs/";
        static readonly Dictionary<string, string> s_cache = new Dictionary<string, string>();
        static readonly Dictionary<string, string> s_origin = new Dictionary<string, string>();
        static readonly Dictionary<string, SpecBase> s_base = new Dictionary<string, SpecBase>();

        public static string DeviceFolder => System.IO.Path.Combine(RunJournal.Folder, "Specs");
        static string DevicePath(string name) => System.IO.Path.Combine(DeviceFolder, name + ".json");

        /// The baked spec's text (Resources, automation builds only). SELF replaces it to plant a build's specs.
        internal static Func<string, string> BakedText = n => { var a = Resources.Load<TextAsset>(Folder + n); return a != null ? a.text : null; };

        public static bool Has(string name) => Text(name) != null;

        // WP-UX step 7: a copy that the PC's Sync pushes while the game runs applies at once (before, only after a restart,
        // and an edit saved meanwhile went on top of the old copy). The device file's write time is noted at each read.
        static readonly Dictionary<string, DateTime> s_seen = new Dictionary<string, DateTime>();
        static DateTime s_lastPoll;
        /// How often (seconds) the device files are looked at for a change on disk. SELF changes it.
        internal static double PollSeconds = 2;

        static DateTime FileStamp(string name)
        {
            try { var p = DevicePath(name); return System.IO.File.Exists(p) ? System.IO.File.GetLastWriteTimeUtc(p) : DateTime.MinValue; }
            catch { return DateTime.MinValue; }
        }

        /// Drops the cached copy of every spec whose device file changed on disk since it was read (e.g. pushed by Sync
        /// on the PC) and raises Saved for it, so a running session judges by the new copy. Throttled unless forced.
        public static List<string> PollForNewCopies(bool force = false)
        {
            var changed = new List<string>();
            var now = DateTime.UtcNow;
            if (!force && (now - s_lastPoll).TotalSeconds < PollSeconds) return changed;
            s_lastPoll = now;
            foreach (var name in s_cache.Keys.ToList())
                if (s_seen.TryGetValue(name, out var seen) && FileStamp(name) != seen) changed.Add(name);
            foreach (var name in changed)
            {
                Invalidate(name);
                QALog.Info("spec", $"{name}: a new copy arrived on this phone (sent by Sync on the PC); it applies now ({Origin(name)})");
                RaiseSaved(name, Revision(name));
            }
            return changed;
        }

        public static string Text(string name)
        {
            PollForNewCopies();
            if (s_cache.TryGetValue(name, out var t)) return t;
            string origin = "missing";
            t = null;
            try
            {
                if (System.IO.File.Exists(DevicePath(name))) { t = System.IO.File.ReadAllText(DevicePath(name)); origin = "device"; }
            }
            catch (Exception e) { QALog.Warn("spec", $"device copy of {name} unreadable, using the baked one: {e.Message}"); t = null; }
            string baked = null;
            try { baked = BakedText(name); } catch (Exception e) { QALog.Warn("spec", $"baked {name} unreadable: {e.Message}"); }
            var state = BaseStateOf(t, baked);
            if (state == SpecBase.Stale)
            {
                // an unedited copy of older specs than this build: nothing of the owner's is lost by using the build's
                var old = Stamp(t);
                MoveToHistory(name, old.revision);
                QALog.Info("spec", $"{name}: the device copy was an unedited copy of older specs (r{old.baseRevision}); this build's r{Stamp(baked).revision} applies (copy kept in history)");
                t = null; state = SpecBase.Baked;
            }
            else if (state == SpecBase.StaleEdited)
            {
                var d = Stamp(t);
                QALog.Warn("spec", $"{name}: the device copy r{d.revision} was edited on older specs (r{d.baseRevision}) than this build (r{Stamp(baked).revision}); it is still used. Pull it (Pull-Specs.ps1 / Sync-Specs.ps1) or Reset to baked");
            }
            if (t == null && baked != null) { t = baked; origin = "baked"; }
            s_cache[name] = t;
            s_origin[name] = origin;
            s_base[name] = state;
            s_seen[name] = FileStamp(name);
            return t;
        }

        /// "device r7", "baked r0" or "missing"; a device copy that needs attention says why (WP-SYNC).
        public static string Origin(string name)
        {
            var t = Text(name);
            if (t == null) return "missing";
            string note;
            switch (BaseState(name))
            {
                case SpecBase.StaleEdited: note = " · edited on older specs than this build"; break;
                case SpecBase.Unknown: note = " · base unknown (made before WP-SYNC, or differs from this build at the same revision)"; break;
                default: note = ""; break;
            }
            return $"{s_origin[name]} r{Revision(name)}{note}";
        }

        /// The device copy against the baked spec (SIGNATURE_INDEX section 5.2).
        public static SpecBase BaseState(string name) { Text(name); return s_base.TryGetValue(name, out var b) ? b : SpecBase.Missing; }

        struct SpecStamp { public int revision, baseRevision; public string contentSha, baseSha; public bool ok; }
        static SpecStamp Stamp(string text)
        {
            var s = new SpecStamp();
            if (text == null) return s;
            try
            {
                var j = JObject.Parse(text);
                s.revision = (int?)j["revision"] ?? 0; s.baseRevision = (int?)j["baseRevision"] ?? -1;
                s.contentSha = (string)j["contentSha"]; s.baseSha = (string)j["baseSha"]; s.ok = true;
            }
            catch { }
            return s;
        }

        /// Pure: which specs a device copy was made from, compared with the build's (null text = absent).
        public static SpecBase BaseStateOf(string deviceText, string bakedText)
        {
            if (deviceText == null) return bakedText == null ? SpecBase.Missing : SpecBase.Baked;
            var d = Stamp(deviceText);
            var edited = string.IsNullOrEmpty(d.contentSha) || d.contentSha != d.baseSha;
            var b = Stamp(bakedText);
            // no baked spec or no baked stamp (Editor, a build before WP-SYNC): staleness can't be told
            if (bakedText == null || string.IsNullOrEmpty(b.contentSha)) return edited ? SpecBase.Edited : SpecBase.Current;
            if (!edited && d.contentSha == b.contentSha) return SpecBase.Current;
            if (!d.ok || string.IsNullOrEmpty(d.baseSha)) return SpecBase.Unknown;
            if (d.baseSha == b.contentSha) return edited ? SpecBase.Edited : SpecBase.Current;
            if (d.baseRevision > b.revision) return edited ? SpecBase.NewerEdited : SpecBase.Newer;
            if (d.baseRevision >= 0 && d.baseRevision < b.revision) return edited ? SpecBase.StaleEdited : SpecBase.Stale;
            return SpecBase.Unknown;
        }

        /// A free history path: <name>.r<n>.json, or <name>.r<n>.<time>.json when that one exists (never overwritten).
        static string HistoryPath(string name, int revision)
        {
            var dir = System.IO.Path.Combine(DeviceFolder, "history");
            System.IO.Directory.CreateDirectory(dir);
            var p = System.IO.Path.Combine(dir, $"{name}.r{revision}.json");
            if (System.IO.File.Exists(p)) p = System.IO.Path.Combine(dir, $"{name}.r{revision}.{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.json");
            return p;
        }

        static void MoveToHistory(string name, int revision)
        {
            var path = DevicePath(name);
            if (!System.IO.File.Exists(path)) return;
            System.IO.File.Copy(path, HistoryPath(name, revision), false);
            System.IO.File.Delete(path);
        }

        public static int Revision(string name)
        {
            var t = Text(name);
            if (t == null) return -1;
            try { return (int?)JObject.Parse(t)["revision"] ?? 0; } catch { return 0; }
        }

        /// Writes the device copy: revision + 1, editedUtc, editedBy; the previous device copy goes to history.
        /// WP-SYNC: the copy keeps (or, made from the baked one, gets) baseSha / baseRevision, and loses contentSha.
        public static int Save(string name, JObject spec, string editedBy)
        {
            var revision = Math.Max(0, Revision(name)) + 1;
            if (spec["baseSha"] == null && spec["contentSha"] != null)
            {
                spec["baseSha"] = spec["contentSha"];
                spec["baseRevision"] = (int?)spec["revision"] ?? 0;
            }
            spec.Remove("contentSha");
            spec["revision"] = revision;
            spec["editedUtc"] = DateTime.UtcNow.ToString("o");
            spec["editedBy"] = editedBy;
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(DeviceFolder, "history"));
            var path = DevicePath(name);
            if (System.IO.File.Exists(path))
                System.IO.File.Copy(path, HistoryPath(name, revision - 1), false);
            var tmp = path + ".tmp";
            System.IO.File.WriteAllText(tmp, spec.ToString(Formatting.Indented));
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            System.IO.File.Move(tmp, path);
            Invalidate(name);
            QALog.Info("spec", $"saved {name} r{revision} ({editedBy}) -> {path}");
            RaiseSaved(name, revision);
            return revision;
        }

        /// Drops the device copy (history is kept), so the baked spec applies again.
        public static void ResetToBaked(string name)
        {
            var path = DevicePath(name);
            if (System.IO.File.Exists(path))
            {
                System.IO.File.Copy(path, HistoryPath(name, Revision(name)), false);
                System.IO.File.Delete(path);
            }
            Invalidate(name);
            QALog.Info("spec", $"{name}: device copy removed, now {Origin(name)}");
            RaiseSaved(name, Revision(name));
        }

        /// Raised after Save and ResetToBaked (WP-V3): a running Validator session picks up the new rules.
        public static event Action<string, int> Saved;
        static void RaiseSaved(string name, int revision)
        {
            try { Saved?.Invoke(name, revision); } catch (Exception e) { QALog.Warn("spec", "a Saved listener failed: " + e.Message); }
        }

        public static void Invalidate(string name = null)
        {
            if (name == null) { s_cache.Clear(); s_origin.Clear(); s_base.Clear(); s_seen.Clear(); }
            else { s_cache.Remove(name); s_origin.Remove(name); s_base.Remove(name); s_seen.Remove(name); }
            QASpecs.Reload();
        }

        public static T Get<T>(string name) where T : class
        {
            var t = Text(name);
            return t == null ? null : JsonConvert.DeserializeObject<T>(t);
        }

        public static JObject Json(string name)
        {
            var t = Text(name);
            return t == null ? null : JObject.Parse(t);
        }

        /// name, version/importedAt, sha and source of every baked spec, for the report environment.
        public static List<Dictionary<string, string>> Describe(IEnumerable<string> names)
        {
            var list = new List<Dictionary<string, string>>();
            foreach (var n in names)
            {
                var text = Text(n);
                if (text == null) continue;
                var j = JObject.Parse(text);
                list.Add(new Dictionary<string, string>
                {
                    { "name", n },
                    { "version", (string)(j["version"] ?? j["importedAt"] ?? "") },
                    { "origin", Origin(n) },
                    { "editedBy", (string)(j["editedBy"] ?? "") },
                    { "contentSha", (string)(j["contentSha"] ?? "") },
                    { "base", BaseState(n).ToString() },
                    { "sha", Sha(text).Substring(0, 12) },
                    { "source", (string)(j["source"] ?? "") },
                });
            }
            return list;
        }

        static string Sha(string text)
        {
            using (var h = SHA256.Create()) return string.Concat(h.ComputeHash(Encoding.UTF8.GetBytes(text)).Select(b => b.ToString("x2")));
        }
    }

    /// A device copy against the build's baked spec (WP-SYNC, SIGNATURE_INDEX section 5.2). Stale (an unedited copy
    /// of older specs) is retired when it is loaded, so it is only seen by BaseStateOf.
    public enum SpecBase { Missing, Baked, Current, Edited, Newer, NewerEdited, Stale, StaleEdited, Unknown }

    /// test_manifest.json, written at build time by the editor's TestManifestBaker.
    public sealed class TestManifest
    {
        public string schema; public string spec; public int count; public List<string> ids = new List<string>();
        public BuildStamp build;
    }

    public sealed class BuildStamp
    {
        public string profile; public List<string> defines = new List<string>(); public string commit; public string unity; public string builtAtUtc;
        public string version; public int versionCode; public string bundleId;
    }

    /// Finds tests by [QATest] across loaded assemblies (identity from attribute strings, RULES R3.3) and checks
    /// the count against the baked manifest, which detects IL2CPP stripping.
    public static class TestRegistry
    {
        static List<TestDescriptor> s_all;

        public static IReadOnlyList<TestDescriptor> Discover()
        {
            if (s_all != null) return s_all;
            var found = new List<TestDescriptor>();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                foreach (var t in types)
                {
                    if (t.IsAbstract || !typeof(QATestCase).IsAssignableFrom(t)) continue;
                    var a = t.GetCustomAttribute<QATestAttribute>();
                    if (a == null) continue;
                    found.Add(new TestDescriptor
                    {
                        Id = a.Id, Title = a.Title, Suite = a.Suite, Tier = a.Tier, Input = a.Input, Fixture = a.Fixture,
                        KnownIssue = a.KnownIssue, ExpectedResult = a.ExpectedResult, NeedsEnvironment = a.NeedsEnvironment, Relaunches = a.Relaunches, PersonCanHelp = a.PersonCanHelp, TimeoutSec = a.TimeoutSec,
                        FailurePicture = a.FailurePicture, Type = t, Assembly = asm.GetName().Name,
                    });
                }
            }
            s_all = found.OrderBy(d => d.Id, StringComparer.Ordinal).ToList();
            return s_all;
        }

        public static IReadOnlyList<string> Suites() => Discover().Select(d => d.Suite).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();

        public static TestManifest Manifest => SpecStore.Get<TestManifest>("test_manifest");
        public static int BakedCount => Manifest?.count ?? -1;

        /// Null when discovery matches the manifest (or no manifest, e.g. in the Editor); else a description.
        public static string StrippingProblem()
        {
            var m = Manifest;
            if (m == null) return null;
            var have = new HashSet<string>(Discover().Select(d => d.Id));
            var missing = m.ids.Where(id => !have.Contains(id)).ToList();
            return missing.Count == 0 ? null : $"{missing.Count} test(s) in the build manifest are missing at runtime (stripped?): {string.Join(", ", missing)}";
        }
    }
}
