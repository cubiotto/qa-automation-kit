#if QA_AUTOMATION
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace QA.Automation.UnitTests.Scanner
{
    /// The game's compiled types (the Editor's Assembly-CSharp is not obfuscated) and its prefabs, for the game map.
    public sealed class GameCodeIndex
    {
        public readonly List<Type> Types;
        readonly Dictionary<string, Type> m_byFull = new Dictionary<string, Type>(StringComparer.Ordinal);
        readonly List<(string path, GameObject root)> m_prefabs = new List<(string, GameObject)>();
        readonly Dictionary<Type, (string prefab, Transform at)> m_prefabOf = new Dictionary<Type, (string, Transform)>();
        public const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        public GameCodeIndex(IScanBindings b)
        {
            var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Assembly-CSharp");
            Type[] ts = new Type[0];
            if (asm != null) { try { ts = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { ts = e.Types.Where(t => t != null).ToArray(); } }
            Types = ts.Where(t => t.FullName != null && !t.FullName.StartsWith("QA.", StringComparison.Ordinal) && !t.FullName.Contains("<")).ToList();
            foreach (var t in Types) m_byFull[t.FullName.Replace('+', '.')] = t;
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", b.PrefabRoots.ToArray()))
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                try { var go = AssetDatabase.LoadAssetAtPath<GameObject>(p); if (go != null) m_prefabs.Add((p, go)); } catch (Exception) { }
            }
            m_prefabs.Sort((x, y) => string.CompareOrdinal(x.path, y.path));
        }

        public Type Find(string fullName) => fullName != null && m_byFull.TryGetValue(fullName, out var t) ? t : null;
        public Type FindSimple(string name) => Types.FirstOrDefault(t => t.Name == name);

        /// The prefab holding a component of this type, and the component's transform (screens are prefab roots).
        public (string prefab, Transform at) PrefabOf(Type t)
        {
            if (t == null) return (null, null);
            if (m_prefabOf.TryGetValue(t, out var r)) return r;
            r = (null, null);
            foreach (var (path, root) in m_prefabs)
            {
                var c = root.GetComponentInChildren(t, true);
                if (c != null) { r = (path, c.transform); break; }
            }
            return m_prefabOf[t] = r;
        }

        public static string PathOf(Transform t, Transform root)
        {
            var parts = new List<string>();
            for (var x = t; x != null && x != root; x = x.parent) parts.Add(x.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        /// "Atom.SaveDataManager.Instance.UserData.Level": the longest type prefix, then fields/properties (the first one
        /// static). Returns the final member type, or null with the reason.
        public Type ResolvePath(string path, out string why)
        {
            why = null;
            var parts = (path ?? "").Split('.');
            for (int k = parts.Length - 1; k >= 1; k--)
            {
                var t = Find(string.Join(".", parts.Take(k)));
                if (t == null) continue;
                var cur = t; bool first = true;
                for (int i = k; i < parts.Length; i++)
                {
                    var flags = first ? BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy : All | BindingFlags.FlattenHierarchy;
                    var f = cur.GetField(parts[i], flags); var p = f == null ? cur.GetProperty(parts[i], flags) : null;
                    if (f == null && p == null) { why = $"{cur.FullName} has no {(first ? "static " : "")}member '{parts[i]}'"; return null; }
                    cur = f != null ? f.FieldType : p.PropertyType; first = false;
                }
                return cur;
            }
            why = $"no type in '{path}'";
            return null;
        }

        /// "DinoDoku.GameConfigs.LEVEL_UNLOCK_HINT_BOOSTER" → its value (const or static readonly), or null.
        public object Constant(string full, out string why)
        {
            why = null;
            int dot = (full ?? "").LastIndexOf('.');
            var t = dot > 0 ? Find(full.Substring(0, dot)) : null;
            if (t == null) { why = $"no type for '{full}'"; return null; }
            var f = t.GetField(full.Substring(dot + 1), BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (f == null) { why = $"{t.FullName} has no constant '{full.Substring(dot + 1)}'"; return null; }
            try { return f.IsLiteral ? f.GetRawConstantValue() : f.GetValue(null); } catch (Exception e) { why = e.Message; return null; }
        }

        /// The full name of a constant given as "Type.NAME" (the source facts' key).
        public string FullConstant(string key)
        {
            int dot = key.LastIndexOf('.');
            var t = dot > 0 ? FindSimple(key.Substring(0, dot)) : null;
            return t == null ? key : t.FullName.Replace('+', '.') + key.Substring(dot);
        }
    }

    // ---------------------------------------------------------------- every map entry exists in the code (UNIT-MAP-001)
    public sealed class GameMapCheckRow { public string section, id, detail; public bool ok; }

    public sealed class GameMapCheck
    {
        public List<GameMapCheckRow> rows = new List<GameMapCheckRow>();
        public int Bad => rows.Count(r => !r.ok);
        public string Summary => Bad == 0 ? $"all {rows.Count} entries of the map exist in the code" : $"{Bad} of {rows.Count} entries of the map do not exist in the code";

        public static GameMapCheck Run(GameMap map, GameCodeIndex ix)
        {
            var c = new GameMapCheck();
            void Row(string s, string id, bool ok, string detail) => c.rows.Add(new GameMapCheckRow { section = s, id = id, ok = ok, detail = detail });
            var ui = ix.Find(map.uiController);
            Row("screens", "UI controller", ui != null, map.uiController);
            Type ScreenType(string id) => ix.Find(map.screens.FirstOrDefault(s => s.id == id)?.type);
            bool HasPath(Type t, string path, out string where)
            {
                var (prefab, at) = ix.PrefabOf(t); where = prefab;
                return at != null && (string.IsNullOrEmpty(path) || at.Find(path) != null);
            }
            foreach (var s in map.screens)
            {
                var t = ix.Find(s.type);
                Row("screens", s.id, t != null && (ui == null || ui.IsAssignableFrom(t)), t == null ? $"no type {s.type}" : ui != null && !ui.IsAssignableFrom(t) ? $"{s.type} is not a {map.uiController}" : s.type);
                if (s.back != null) Row("screens", s.id + " back", map.actions.Any(a => a.id == s.back), "action " + s.back);
                if (s.primary != null) Row("screens", s.id + " main button", t != null && HasPath(t, s.primary, out var w1), $"{s.primary} in {ix.PrefabOf(t).prefab ?? "(no prefab)"}");
            }
            foreach (var a in map.actions)
            {
                var t = ScreenType(a.screen);
                bool path = t != null && HasPath(t, a.path, out var w);
                bool method = t != null && t.GetMethods(GameCodeIndex.All | BindingFlags.FlattenHierarchy).Any(m => m.Name == a.method && m.GetParameters().Length <= 1);
                Row("actions", a.id, path && method, t == null ? $"no screen {a.screen}" : $"{(path ? "" : "no " + a.path + " in " + (ix.PrefabOf(t).prefab ?? "(no prefab)") + "; ")}{(method ? "" : "no method " + t.Name + "." + a.method + "; ")}{a.path} -> {a.method}".TrimEnd(' ', ';'));
            }
            foreach (var s in map.state)
            {
                var t = ix.ResolvePath(s.path, out var why);
                bool typeOk = t != null && (s.type == "int" ? t == typeof(int) : s.type == "bool" ? t == typeof(bool) : true);
                Row("state", s.key, typeOk, t == null ? why : typeOk ? s.path : $"{s.path} is {t.Name}, not {s.type}");
            }
            foreach (var p in map.prefs)
            {
                if (p.constant == null) { Row("prefs", p.key, !string.IsNullOrEmpty(p.value), "key \"" + p.value + "\" (literal)"); continue; }
                var v = ix.Constant(p.constant, out var why);
                Row("prefs", p.key, v != null && (string)v == p.value, v == null ? why : $"{p.constant} = \"{v}\"");
            }
            foreach (var u in map.unlocks)
            {
                var v = ix.Constant(u.constant, out var why);
                Row("unlocks", u.feature + " level", v is int, v == null ? why : $"{u.constant} = {v}");
                var t = ScreenType(u.screen);
                foreach (var (what, path) in new[] { ("bar", u.bar), ("lock", u.@lock), ("button", u.button), ("label", u.label) })
                    if (path != null) Row("unlocks", u.feature + " " + what, t != null && HasPath(t, path, out var w), $"{path} in {(t != null ? ix.PrefabOf(t).prefab : "(no screen " + u.screen + ")")}");
                if (u.tutorial != null) Row("unlocks", u.feature + " tutorial", map.prefs.Any(p => p.key == u.tutorial), "prefs " + u.tutorial);
            }
            if (map.roles != null)
            {
                // WP-AUTO step 3b (D-069): the play button is on Home, the win exit on the win popup, the screens exist
                var r = map.roles;
                MapAction Act(string id) => map.actions.FirstOrDefault(a => a.id == id);
                bool Screen(string id) => id != null && map.screens.Any(s => s.id == id) && ScreenType(id) != null;
                Row("roles", "play button", Act(r.play)?.screen == map.home, Act(r.play) == null ? $"no action {r.play}" : $"{r.play} on {Act(r.play).screen}{(Act(r.play).screen == map.home ? "" : ", not on Home (" + map.home + ")")}");
                Row("roles", "gameplay screen", Screen(r.gameplay), r.gameplay ?? "(none)");
                Row("roles", "win popup", Screen(r.win), r.win ?? "(none)");
                Row("roles", "win popup exit", Act(r.winExit)?.screen == r.win, Act(r.winExit) == null ? $"no action {r.winExit}" : $"{r.winExit} on {Act(r.winExit).screen}{(Act(r.winExit).screen == r.win ? "" : ", not on the win popup")}");
                // WP-TRUST T4 (D-072): the lose popup exists and its restart button is on it
                if (r.lose != null) Row("roles", "lose popup", Screen(r.lose), r.lose);
                if (r.loseRestart != null) Row("roles", "lose popup restart", Act(r.loseRestart)?.screen == r.lose, Act(r.loseRestart) == null ? $"no action {r.loseRestart}" : $"{r.loseRestart} on {Act(r.loseRestart).screen}{(Act(r.loseRestart).screen == r.lose ? "" : ", not on the lose popup")}");
            }
            if (map.ads?.@switch != null) { var t = ix.ResolvePath(map.ads.@switch.path, out var why); Row("ads", "ads switch", t == typeof(bool), t == null ? why : map.ads.@switch.path); }
            if (map.ads?.toggle != null)
            {
                var (prefab, at) = ix.PrefabOf(ix.Find(map.cheatPanel?.type));
                var tg = at?.Find(map.ads.toggle.path);
                Row("ads", "ads toggle", tg != null && tg.GetComponent<Toggle>() != null, tg == null ? $"no {map.ads.toggle.path} in {prefab ?? "(no Cheat Panel prefab)"}" : tg.GetComponent<Toggle>() == null ? $"{map.ads.toggle.path} is not a Toggle" : $"{map.ads.toggle.path} (Toggle) in {prefab}");
            }
            if (map.ads?.cooldown != null) { var v = ix.Constant(map.ads.cooldown.constant, out var why); Row("ads", "interstitial cooldown", v != null, v == null ? why : $"{map.ads.cooldown.constant} = {v}"); }
            if (map.cheatPanel != null)
            {
                var t = ix.Find(map.cheatPanel.type);
                Row("cheatPanel", "type", t != null, map.cheatPanel.type);
                Row("cheatPanel", "instance", t != null && ix.ResolvePath(map.cheatPanel.type + ".Instance", out var whyI) != null, map.cheatPanel.type + ".Instance (the generated code reaches the panel through it)");
                var (prefab, at) = ix.PrefabOf(t);
                var content = at?.Find(map.cheatPanel.content);
                Row("cheatPanel", "content", content != null, $"{map.cheatPanel.content} in {prefab ?? "(no prefab)"}");
                Row("cheatPanel", "template button", content != null && content.Find(map.cheatPanel.template) != null, $"{map.cheatPanel.template} under {map.cheatPanel.content}");
            }
            // WP-AUTO step 4b-c: each word reads a state key or the board, or names a popup (and its claim button on it)
            foreach (var x in map.levelFacts ?? new List<MapLevelFact>())
            {
                bool read = x.read == null || x.read == "picture.size" || map.state.Any(s => s.key == x.read);
                bool screen = x.screen == null || map.screens.Any(s => s.id == x.screen);
                bool claim = x.claim == null || map.actions.Any(a => a.id == x.claim && a.screen == x.screen);
                bool one = (x.read == null) != (x.screen == null);
                Row("levelFacts", x.word ?? "(none)", !string.IsNullOrWhiteSpace(x.word) && read && screen && claim && one,
                    (x.read != null ? $"reads {x.read}{(read ? "" : ": not a state key nor picture.size")}" : $"popup {x.screen}{(screen ? "" : ": not a screen")}") +
                    (one ? "" : ": give read or screen, not both") + (x.claim == null ? "" : claim ? $", claimed by {x.claim}" : $", {x.claim}: not an action on {x.screen}"));
            }
            // WP-AUTO step 4b-e: the stored save is a type the game's reader returns, from a saved key, mirroring a state root
            foreach (var s in map.stored ?? new List<MapStored>())
            {
                var t = ix.Find(s.type);
                var root = ix.ResolvePath(s.root, out var whyR);
                int dot = (s.read ?? "").LastIndexOf('.');
                var reader = dot > 0 ? ix.Find(s.read.Substring(0, dot)) : null;
                bool read = reader != null && reader.GetMethods(BindingFlags.Public | BindingFlags.Static).Any(m => m.Name == s.read.Substring(dot + 1) && m.IsGenericMethodDefinition && m.GetParameters().Length == 2);
                bool pref = map.prefs.Any(p => p.key == s.pref);
                Row("stored", s.id ?? "(none)", t != null && root == t && read && pref,
                    t == null ? $"no type {s.type}" : root != t ? $"{s.root} is {(root == null ? whyR : root.Name)}, not {s.type}" : !read ? $"no reader {s.read}<T>(key, default)" : !pref ? $"prefs {s.pref}: not a saved key" : $"{s.type} from {s.pref} by {s.read}");
            }
            // each display is on a screen of the map, its objects exist in that screen's prefab (up to a "*": made at run
            // time), and it reads a state key or a saved key
            var kinds = new[] { "number", "text", "fraction", "icons", "switch", "shown", "none" };
            foreach (var d in map.displays ?? new List<MapDisplay>())
            {
                string id = (d.feature ?? "(none)") + (d.screen != null ? " on " + d.screen : "");
                bool kind = kinds.Contains(d.kind);
                bool fmt = d.kind != "text" && d.kind != "fraction" || (d.format ?? "").Contains("{n}");
                bool save = d.save == null || map.state.Any(s => s.key == d.save);
                bool pref = d.pref == null || map.prefs.Any(p => p.key == d.pref);
                bool reads = d.kind != "none" || d.save != null || d.pref != null;
                var problems = new List<string>();
                if (!kind) problems.Add($"kind '{d.kind}' is not one of {string.Join(", ", kinds)}");
                if (!fmt) problems.Add($"format '{d.format}' has no {{n}}");
                if (!save) problems.Add($"save {d.save}: not a state key");
                if (!pref) problems.Add($"pref {d.pref}: not a saved key");
                if (!reads) problems.Add("reads nothing");
                if (d.@event != null && (string.IsNullOrEmpty(d.@event.name) || string.IsNullOrEmpty(d.@event.param))) problems.Add("event without a name and a parameter");
                if (d.kind != "none")
                {
                    var t = ScreenType(d.screen);
                    if (t == null) problems.Add($"no screen {d.screen}");
                    else
                    {
                        var paths = new List<string> { d.path, d.zero };
                        if (d.kind == "icons") paths.AddRange((d.icons ?? new List<string>()).Select(i => i.Contains("*") ? null : d.path + "/" + i));
                        if (d.kind == "icons" && (d.icons == null || d.icons.Count == 0)) problems.Add("icons: none listed");
                        foreach (var p in paths.Where(p => p != null))
                            if (!HasPath(t, p, out var w)) problems.Add($"no {p} in {ix.PrefabOf(t).prefab ?? "(no prefab)"}");
                        if (d.path == null) problems.Add("no path");
                    }
                }
                Row("displays", id, problems.Count == 0, problems.Count == 0 ? $"{d.kind} {d.path}{(d.save != null ? " · save " + d.save : "")}{(d.pref != null ? " · pref " + d.pref : "")}{(d.@event != null ? " · event " + d.@event.name + "." + d.@event.param : "")}" : string.Join("; ", problems));
            }
            // each happening names a button, a popup or a board change the map knows, and its condition reads a feature or a
            // saved key
            foreach (var h in map.happenings ?? new List<MapHappening>())
            {
                var problems = new List<string>();
                switch (h.by)
                {
                    case "button": if (!map.actions.Any(a => a.id == h.what)) problems.Add($"button {h.what}: not an action"); break;
                    case "popup": if (!map.screens.Any(s => s.id == h.what)) problems.Add($"popup {h.what}: not a screen"); break;
                    case "cells": if (h.what != "fossil" && h.what != "wrong") problems.Add($"cells {h.what}: fossil or wrong"); break;
                    case "event": if (string.IsNullOrWhiteSpace(h.what)) problems.Add("event: no name"); break;
                    default: problems.Add($"by '{h.by}': button, popup, cells or event"); break;
                }
                if (h.judgeOn != null && !map.screens.Any(s => s.id == h.judgeOn)) problems.Add($"judgeOn {h.judgeOn}: not a screen");
                if (h.@if != null)
                {
                    var m = System.Text.RegularExpressions.Regex.Match(h.@if, @"^([\w.]+)\s*(>|=)\s*(-?\d+)$");
                    var key = m.Success ? m.Groups[1].Value : null;
                    if (!m.Success) problems.Add($"if '{h.@if}': write <feature>>N or <feature or saved key>=N");
                    else if (!(map.displays ?? new List<MapDisplay>()).Any(d => d.feature == key) && !map.prefs.Any(p => p.key == key)) problems.Add($"if {key}: not a feature nor a saved key");
                }
                if (string.IsNullOrWhiteSpace(h.word)) problems.Add("no word");
                Row("happenings", h.word ?? "(none)", problems.Count == 0, problems.Count == 0 ? $"{h.by} {h.what}{(h.@if != null ? " if " + h.@if : "")}" : string.Join("; ", problems));
            }
            // WP-AUTO step 3e (D-074): a known bug names an expectation the way the scanner does, and a finding id
            foreach (var k in map.knownBugs ?? new List<MapKnownBug>())
            {
                bool id = k.expectation != null && System.Text.RegularExpressions.Regex.IsMatch(k.expectation, @"^(tracking_plan|unlock_flow|iap_spec|level_spec):\S+$");
                bool finding = k.finding != null && System.Text.RegularExpressions.Regex.IsMatch(k.finding, @"^F-\d{3}$");
                Row("knownBugs", k.expectation ?? "(none)", id && finding, $"{k.finding}{(id ? "" : ": not an expectation id like tracking_plan:param:<event>.<param>")}{(finding ? "" : ": not a finding id like F-026")}");
            }
            return c;
        }
    }

    // ---------------------------------------------------------------- a map from the code alone (SIGNATURE_INDEX section 13)
    public static class GameMapDrafter
    {
        static readonly Regex s_caps = new Regex("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])");
        public static string Snake(string s) => s_caps.Replace(s ?? "", "_").Replace("__", "_").ToLowerInvariant().Trim('_');

        public static GameMap Draft(IScanBindings b, CodeFacts facts, GameCodeIndex ix, string uiControllerHint = "UIController")
        {
            var m = new GameMap { game = b.Game, comment = "Drafted by the Code Scanner from the code alone: every entry is to check by hand (D-063)." };
            const string D = "draft";
            // screens: concrete subclasses of the studio's UI controller, with the prefab that holds each
            var ui = ix.Types.FirstOrDefault(t => t.Name == uiControllerHint && !t.IsInterface);
            m.uiController = ui?.FullName;
            if (ui != null)
                foreach (var t in ix.Types.Where(t => !t.IsAbstract && t != ui && ui.IsAssignableFrom(t)).OrderBy(t => t.FullName, StringComparer.Ordinal))
                {
                    var name = Regex.Replace(t.Name, "(UI|Controller)$", "");
                    var kind = Regex.IsMatch(t.Name, "Popup|Completed|OutOfLives|Reward|Mistake|Notice") ? "popup" : Regex.IsMatch(t.Name, "Setting|Loading") ? "overlay" : "screen";
                    var (prefab, at) = ix.PrefabOf(t);
                    // template code the game never runs (KB section 15): its screens are not the game's
                    if (prefab != null && b.UnusedCode.Any(u => prefab.StartsWith(u, StringComparison.Ordinal))) continue;
                    var sid = kind + "." + Snake(name.Replace("Popup", ""));
                    m.screens.Add(new MapScreen { id = sid, type = t.FullName, status = D, from = prefab ?? "(no prefab found)" });
                    if (at == null) continue;
                    // actions: the prefab's buttons bound to a method of this screen
                    foreach (var btn in at.GetComponentsInChildren<Button>(true))
                    {
                        var path = GameCodeIndex.PathOf(btn.transform, at);
                        for (int i = 0; i < btn.onClick.GetPersistentEventCount(); i++)
                        {
                            var target = btn.onClick.GetPersistentTarget(i); var method = btn.onClick.GetPersistentMethodName(i);
                            if (target == null || string.IsNullOrEmpty(method) || !t.IsInstanceOfType(target)) continue;
                            m.actions.Add(new MapAction { id = sid.Substring(sid.IndexOf('.') + 1) + "." + Snake(Regex.Replace(method, "^(On|Handle)|Btn|Button|Click(ed)?$|Pressed$|Tapped$", "")), screen = sid, path = path, method = method, status = D, from = prefab });
                        }
                    }
                    var back = m.actions.LastOrDefault(a => a.screen == sid && Regex.IsMatch(a.path.Split('/').Last(), "Close|Back|Home", RegexOptions.IgnoreCase));
                    if (back != null) m.screens.Last().back = back.id;
                }
            // state: int/bool members of save-data types reachable from a static Instance (one nested data level)
            foreach (var single in ix.Types.Where(t => HasStaticInstance(t)).OrderBy(t => t.FullName, StringComparer.Ordinal))
                foreach (var (dn, dt) in Members(single, false).Where(x => IsDataType(x.type, b)))
                {
                    void AddMembers(string prefix, Type type, int depth)
                    {
                        foreach (var (n, mt) in Members(type, false))
                        {
                            if (mt == typeof(int) || mt == typeof(bool)) m.state.Add(new MapState { key = Snake(n), path = prefix + "." + n, type = mt == typeof(int) ? "int" : "bool", status = D, from = type.FullName });
                            else if (depth == 0 && mt.IsClass && mt != typeof(string) && mt.Name.EndsWith("Data", StringComparison.Ordinal)) AddMembers(prefix + "." + n, mt, 1);
                        }
                    }
                    AddMembers(single.FullName + ".Instance." + dn, dt, 0);
                }
            // prefs: the string constants of the PlayerPrefs key class, and literal keys used with PlayerPrefs
            foreach (var c in facts.constants.Where(c => c.type == "string" && Regex.IsMatch(c.name.Split('.')[0], "Pref", RegexOptions.IgnoreCase) && !b.UnusedCode.Any(u => (c.where ?? "").StartsWith(u, StringComparison.Ordinal))))
                m.prefs.Add(new MapPref { key = Snake(c.name.Split('.').Last()), constant = ix.FullConstant(c.name), value = c.value?.Trim('"'), type = "?", status = D, from = c.where });
            // PlayerPrefs calls with a known key, outside the template code the game never runs (KB section 15)
            foreach (var p in facts.prefs.Where(p => !string.IsNullOrEmpty(p.key) && p.pattern == null && !b.UnusedCode.Any(u => (p.where ?? "").StartsWith(u, StringComparison.Ordinal))).GroupBy(p => p.key))
                if (!m.prefs.Any(x => x.value == p.Key)) m.prefs.Add(new MapPref { key = Snake(p.Key), value = p.Key, type = p.First().op, status = D, from = p.First().where });
            // unlocks: level constants, and the "...Locked" objects of the screens with their label and button
            foreach (var c in facts.constants.Where(c => Regex.IsMatch(c.name, @"\.(LEVEL_UNLOCK|\w*_SHOW_\w*|LEVEL_SHOW)", RegexOptions.IgnoreCase) && (c.type == "int" || c.type == "Int32")))
                m.unlocks.Add(new MapUnlock { feature = Snake(c.name.Split('.').Last()), constant = ix.FullConstant(c.name), status = D, from = c.where });
            foreach (var s in m.screens)
            {
                var (prefab, at) = ix.PrefabOf(ix.Find(s.type));
                if (at == null) continue;
                foreach (var lk in at.GetComponentsInChildren<Transform>(true).Where(x => x.name.EndsWith("Locked", StringComparison.Ordinal)))
                {
                    var word = lk.name.Substring(0, lk.name.Length - 6);
                    var label = lk.GetComponentsInChildren<Component>(true).FirstOrDefault(x => x != null && x.GetType().Name.Contains("Text"));
                    var btn = lk.parent != null ? lk.parent.GetComponentsInChildren<Button>(true).FirstOrDefault(x => x.transform != lk && x.name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) : null;
                    var u = m.unlocks.FirstOrDefault(x => x.@lock == null && x.constant != null && x.constant.ToUpperInvariant().Contains(word.ToUpperInvariant()));
                    if (u == null) { u = new MapUnlock { feature = Snake(word), status = D, from = prefab }; m.unlocks.Add(u); }
                    u.screen = s.id; u.@lock = GameCodeIndex.PathOf(lk, at);
                    if (label != null) u.label = GameCodeIndex.PathOf(label.transform, at);
                    if (btn != null) u.button = GameCodeIndex.PathOf(btn.transform, at);
                }
            }
            // the Cheat Panel, its ads switch; the interstitial cooldown constant
            var cheat = ix.Types.Where(t => typeof(MonoBehaviour).IsAssignableFrom(t) && Regex.IsMatch(t.Name, "Cheat.*(Menu|Panel)")).OrderBy(t => t.Name.Length).FirstOrDefault();
            if (cheat != null)
            {
                var (prefab, at) = ix.PrefabOf(cheat);
                var scroll = at != null ? at.GetComponentsInChildren<ScrollRect>(true).FirstOrDefault() : null;
                var content = scroll != null ? scroll.content : null;
                var template = content != null ? content.Cast<Transform>().FirstOrDefault(x => x.GetComponent<Button>() != null && x.GetComponent<Toggle>() == null) : null;
                m.cheatPanel = new MapCheat { type = cheat.FullName, content = content != null ? GameCodeIndex.PathOf(content, at) : null, template = template?.name, status = D, from = prefab };
                var sw = Members(cheat, false).FirstOrDefault(x => x.type == typeof(bool) && Regex.IsMatch(x.name, "Ad.*On", RegexOptions.IgnoreCase));
                if (sw.name != null && HasStaticInstance(cheat)) m.ads.@switch = new MapMember { path = cheat.FullName + ".Instance." + sw.name, type = "bool", status = D, from = cheat.FullName };
                // the panel's ads switch: a Toggle named for ads ("Toggle_Ad", "AdToggle"), not the ad counter
                var tg = at != null ? at.GetComponentsInChildren<Toggle>(true).FirstOrDefault(x => Regex.IsMatch(x.name, @"^(Toggle[_ ]?Ads?|Ads?[_ ]?Toggle)$", RegexOptions.IgnoreCase)) : null;
                if (tg != null) m.ads.toggle = new MapPath { path = GameCodeIndex.PathOf(tg.transform, at), status = D, from = prefab };
            }
            // roles (WP-AUTO step 3b, D-069): the gameplay screen and the win popup by their type names; the play button =
            // Home's button bound to a Play/Start method; the win exit = the win popup's way back
            var home = m.screens.FirstOrDefault(s => Regex.IsMatch(s.type.Split('.').Last(), "^(MainMenu|Home|Menu)", RegexOptions.IgnoreCase));
            var gameplay = m.screens.FirstOrDefault(s => Regex.IsMatch(s.type.Split('.').Last(), "Game ?play", RegexOptions.IgnoreCase));
            // the main win popup, not a side mode's (daily, event, bonus levels)
            var win = m.screens.Where(s => Regex.IsMatch(s.type.Split('.').Last(), "Completed|Win|Victory|LevelComplete", RegexOptions.IgnoreCase))
                               .OrderBy(s => Regex.IsMatch(s.type.Split('.').Last(), "Daily|Event|Bonus|Special", RegexOptions.IgnoreCase) ? 1 : 0).FirstOrDefault();
            m.home = home?.id;
            var play = home == null ? null : m.actions.FirstOrDefault(a => a.screen == home.id && Regex.IsMatch(a.method, "Play|Start", RegexOptions.IgnoreCase));
            // the lose popup (WP-TRUST T4) by its type name, and its button bound to a Restart/Retry/Replay method
            var lose = m.screens.FirstOrDefault(s => Regex.IsMatch(s.type.Split('.').Last(), "OutOfLives|Fail|Lose|GameOver", RegexOptions.IgnoreCase));
            var restart = lose == null ? null : m.actions.FirstOrDefault(a => a.screen == lose.id && Regex.IsMatch(a.method + " " + a.path, "Restart|Retry|Replay", RegexOptions.IgnoreCase));
            if (gameplay != null || win != null || play != null)
                m.roles = new MapRoles { play = play?.id, gameplay = gameplay?.id, win = win?.id, winExit = win?.back, lose = lose?.id, loseRestart = restart?.id, status = D, from = "screen type names, Home's Play/Start button, the win popup's back button, the lose popup's Restart button" };
            var cd = facts.constants.FirstOrDefault(c => Regex.IsMatch(c.name, @"^\w*Ad\w*\.\w*(DELAY|COOLDOWN|BETWEEN)\w*", RegexOptions.IgnoreCase));
            if (cd != null) m.ads.cooldown = new MapConst { constant = ix.FullConstant(cd.name), status = D, from = cd.where };
            if (facts.levels.Count > 0) m.save = new MapSave { levelCount = facts.levels.Max(l => l.id), status = D, from = b.LevelsFolder };
            return m;
        }

        static bool HasStaticInstance(Type t) =>
            t.GetProperty("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy) is PropertyInfo p && t.IsAssignableFrom(p.PropertyType)
            || t.GetField("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy) is FieldInfo f && t.IsAssignableFrom(f.FieldType);

        static bool IsDataType(Type t, IScanBindings b) =>
            t != null && t.IsClass && t != typeof(string) && (t.Name == b.FlagOwner || Regex.IsMatch(t.Name, "(Save|User)Data|GameData"));

        /// Instance fields and properties declared by the type (public or not), compiler-generated ones left out.
        static IEnumerable<(string name, Type type)> Members(Type t, bool statics)
        {
            var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly | (statics ? BindingFlags.Static : BindingFlags.Instance);
            foreach (var f in t.GetFields(flags)) if (!f.Name.Contains("<")) yield return (f.Name, f.FieldType);
            foreach (var p in t.GetProperties(flags)) if (p.GetIndexParameters().Length == 0) yield return (p.Name, p.PropertyType);
        }
    }
}
#endif
