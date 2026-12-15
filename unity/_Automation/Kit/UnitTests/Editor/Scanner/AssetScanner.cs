#if QA_AUTOMATION
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace QA.Automation.UnitTests.Scanner
{
    /// The facts that aren't C# source: compiled constants (reflection), prefab button bindings (AssetDatabase),
    /// the IAP catalog, level and chapter files. Read only: nothing is instantiated or saved.
    public static class AssetScanner
    {
        /// const, static readonly and static fields with a primitive, string or enum value, from the Editor's
        /// (unobfuscated) Assembly-CSharp, keyed "Type.NAME" like the source side. Only types declared in the
        /// scanned source are kept (declaredTypes).
        public static Dictionary<string, object> Constants(ICollection<string> declaredTypes, ISet<string> ambiguous = null)
        {
            var r = new Dictionary<string, object>();
            var owner = new Dictionary<string, string>();                                    // key → full type name
            var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Assembly-CSharp");
            if (asm == null) return r;
            Type[] types;
            try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
            foreach (var t in types)
            {
                if (!declaredTypes.Contains(t.Name)) continue;
                // static fields of components are runtime state, and reading them would run their initializers
                bool literalsOnly = typeof(UnityEngine.Object).IsAssignableFrom(t);
                foreach (var f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (f.Name.Contains("<")) continue;                                       // compiler-generated
                    if (literalsOnly && !f.IsLiteral) continue;
                    var ft = f.FieldType;
                    if (!(ft.IsPrimitive || ft == typeof(string) || ft == typeof(decimal) || ft.IsEnum)) continue;
                    try
                    {
                        object v = f.IsLiteral ? f.GetRawConstantValue() : f.GetValue(null);
                        if (ft.IsEnum) v = new EnumVal { Type = ft.Name, Member = Enum.GetName(ft, v) ?? v?.ToString() };
                        var key = t.Name + "." + f.Name;
                        if (!r.ContainsKey(key)) { r[key] = v; owner[key] = t.FullName; }
                        else if (owner[key] != t.FullName) ambiguous?.Add(key);             // e.g. two classes named ItemId
                    }
                    catch (Exception) { /* a static constructor that needs the running game: the source value is used */ }
                }
            }
            return r;
        }

        public static void Buttons(IScanBindings b, CodeFacts facts)
        {
            var guids = AssetDatabase.FindAssets("t:Prefab", b.PrefabRoots.ToArray());
            foreach (var guid in guids.OrderBy(g => AssetDatabase.GUIDToAssetPath(g), StringComparer.Ordinal))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                GameObject root;
                try { root = AssetDatabase.LoadAssetAtPath<GameObject>(path); }
                catch (Exception e) { facts.unparsed.Add(new UnparsedFact { where = path, what = "prefab: " + e.Message }); continue; }
                if (root == null) continue;
                string[] lines = null;
                foreach (var btn in root.GetComponentsInChildren<UnityEngine.UI.Button>(true))
                {
                    var goPath = PathOf(btn.transform, root.transform);
                    int n = btn.onClick.GetPersistentEventCount();
                    if (n == 0) { facts.buttons.Add(new ButtonFact { prefab = path, path = goPath, where = path, resolves = false }); continue; }
                    lines = lines ?? File.ReadAllLines(path);
                    for (int i = 0; i < n; i++)
                    {
                        var target = btn.onClick.GetPersistentTarget(i);
                        var method = btn.onClick.GetPersistentMethodName(i);
                        bool resolves = target != null && !string.IsNullOrEmpty(method) &&
                                        target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Any(m => m.Name == method && m.GetParameters().Length <= 1);
                        facts.buttons.Add(new ButtonFact
                        {
                            prefab = path, path = goPath, method = method, target = target != null ? target.GetType().FullName : "(missing)",
                            resolves = resolves, where = path + ":" + MethodLine(lines, btn, method),
                        });
                    }
                }
            }
        }

        static string PathOf(Transform t, Transform root)
        {
            var parts = new List<string>();
            for (var x = t; x != null && x != root; x = x.parent) parts.Add(x.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        /// The line of "m_MethodName: <method>" inside the button's own YAML document.
        static int MethodLine(string[] lines, UnityEngine.Object component, string method)
        {
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(component, out string _, out long localId)) return 0;
            var header = "&" + localId;
            int start = Array.FindIndex(lines, l => l.StartsWith("--- !u!", StringComparison.Ordinal) && l.EndsWith(header, StringComparison.Ordinal));
            if (start < 0) return 0;
            for (int i = start + 1; i < lines.Length && !lines[i].StartsWith("--- ", StringComparison.Ordinal); i++)
                if (lines[i].Trim() == "m_MethodName: " + method) return i + 1;
            return start + 1;
        }

        public static void Products(string projectRoot, IScanBindings b, CodeFacts facts)
        {
            // kit 0.2.0: an empty IapCatalog means the game sells nothing, or the catalog is not bound yet. Nothing to read, and
            // not an unparsed fact (Path.Combine threw on null before, which stopped the whole scan)
            if (string.IsNullOrEmpty(b.IapCatalog)) return;
            var path = Path.Combine(projectRoot, b.IapCatalog);
            if (!File.Exists(path)) { facts.unparsed.Add(new UnparsedFact { where = b.IapCatalog, what = "IAP catalog not found" }); return; }
            var text = File.ReadAllText(path); var lines = text.Split('\n');
            JArray arr;
            try { arr = JArray.Parse(text); } catch (Exception e) { facts.unparsed.Add(new UnparsedFact { where = b.IapCatalog, what = "catalog JSON: " + e.Message }); return; }
            foreach (var p in arr.OfType<JObject>())
            {
                var id = (string)p["BundleId"];
                int line = Array.FindIndex(lines, l => l.Contains("\"BundleId\"") && l.Contains("\"" + id + "\"")) + 1;
                facts.products.Add(new ProductFact
                {
                    id = id, title = (string)p["BundleName"], type = (string)p["Type"], price = (string)p["Price"],
                    payout = (p["Payout"] as JArray)?.Select(x => (string)x["Id"]).ToList() ?? new List<string>(),
                    where = b.IapCatalog + ":" + line,
                });
            }
        }

        static readonly Regex s_levelFile = new Regex(@"^lv(\d+)\.csv$", RegexOptions.IgnoreCase);

        public static void Levels(string projectRoot, IScanBindings b, CodeFacts facts)
        {
            // kit 0.2.0: an empty LevelsFolder or ChaptersFolder means the game keeps none as files, or it is not bound yet.
            // The reader below knows one level format only (lvN.csv, Q = fossil): another game binds an empty folder for now
            var dir = string.IsNullOrEmpty(b.LevelsFolder) ? null : Path.Combine(projectRoot, b.LevelsFolder);
            if (dir == null) { }
            else if (Directory.Exists(dir))
                foreach (var file in Directory.GetFiles(dir))
                {
                    var m = s_levelFile.Match(Path.GetFileName(file)); if (!m.Success) continue;
                    var rows = File.ReadAllText(file).Split('\n').Select(r => r.TrimEnd('\r')).Where(r => r.Length > 0).ToList();
                    var cells = rows.SelectMany(r => r.Split(',')).ToList();
                    facts.levels.Add(new LevelFact
                    {
                        id = int.Parse(m.Groups[1].Value), file = b.LevelsFolder + "/" + Path.GetFileName(file), rows = rows.Count,
                        cols = rows.Count == 0 ? 0 : rows.Max(r => r.Split(',').Length),
                        fossils = cells.Count(c => c.Contains("Q")),
                        colours = cells.Select(c => new string(c.Where(char.IsDigit).ToArray())).Where(d => d.Length > 0).Distinct().Count(),
                    });
                }
            else facts.unparsed.Add(new UnparsedFact { where = b.LevelsFolder, what = "levels folder not found" });
            facts.levels.Sort((x, y) => x.id.CompareTo(y.id));

            if (string.IsNullOrEmpty(b.ChaptersFolder)) return;
            dir = Path.Combine(projectRoot, b.ChaptersFolder);
            if (!Directory.Exists(dir)) { facts.unparsed.Add(new UnparsedFact { where = b.ChaptersFolder, what = "chapters folder not found" }); return; }
            foreach (var file in Directory.GetFiles(dir, "*.json"))
            {
                var rel = b.ChaptersFolder + "/" + Path.GetFileName(file);
                try
                {
                    var text = File.ReadAllText(file); var o = JObject.Parse(text);
                    int line = Array.FindIndex(text.Split('\n'), l => l.Contains("\"chapterId\"")) + 1;
                    facts.chapters.Add(new ChapterFact
                    {
                        id = (int?)o["chapterId"] ?? 0, name = (string)o["chapterDes"], where = rel + ":" + line,
                        levels = (o["dinoPartDatas"] as JArray)?.Select(x => (int?)x["levelId"] ?? 0).ToList() ?? new List<int>(),
                    });
                }
                catch (Exception e) { facts.unparsed.Add(new UnparsedFact { where = rel, what = "chapter JSON: " + e.Message }); }
            }
            facts.chapters.Sort((x, y) => x.id.CompareTo(y.id));
        }
    }
}
#endif
