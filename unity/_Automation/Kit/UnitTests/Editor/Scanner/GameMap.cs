#if QA_AUTOMATION
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace QA.Automation.UnitTests.Scanner
{
    // ---------------------------------------------------------------- game_map.json (schema qa-game-map/1.0)
    // WP-AUTO step 2 (D-067, SIGNATURE_INDEX section 13): the game's facts as data. Types are full names, member paths start
    // at a static root ("Atom.SaveDataManager.Instance.UserData.Level"), GameObject paths are relative to the screen's root.
    // status: proven (ran on a device through the adapter) | draft (from the scanner, check by hand) | confirmed (a QA checked it).

    public sealed class GameMap
    {
        public string schema = "qa-game-map/1.0", comment, game, gameCode, uiController, home;
        public MapEnv env;                                                  // WP-AUTO step 3 (D-068): the test environment
        public MapRoles roles;                                              // WP-AUTO step 3b (D-069): what a template plays with
        public List<MapScreen> screens = new List<MapScreen>();
        public List<MapAction> actions = new List<MapAction>();
        public List<MapState> state = new List<MapState>();
        public List<MapPref> prefs = new List<MapPref>();
        public List<MapUnlock> unlocks = new List<MapUnlock>();
        public MapAds ads = new MapAds();
        public MapCheat cheatPanel;
        public MapSave save;
        public Dictionary<string, string> names = new Dictionary<string, string>();
        public List<MapHook> hooks = new List<MapHook>();
        /// WP-AUTO step 3e (D-074): the proven bugs (RULES R2.2) by expectation id, for the phone, the Code Scanner and the
        /// unit tests alike. Written by people (not drafted, not compared).
        public List<MapKnownBug> knownBugs = new List<MapKnownBug>();
        /// WP-AUTO step 4b-c (SIGNATURE_INDEX section 20): the words a Level case or a Saved progress case may check, each read
        /// from a state key, the board (picture.size) or a popup on screen. Written by people; the phone and the PC read it.
        public List<MapLevelFact> levelFacts = new List<MapLevelFact>();
        /// WP-AUTO step 4b-e (SIGNATURE_INDEX section 22): where a game rule's readings come from. stored = the save as written
        /// to the phone's storage, read back with the game's own reader; displays = where each value is drawn; happenings =
        /// how the phone notices a "when" of a rule without reading the value being judged. Written by people.
        public List<MapStored> stored = new List<MapStored>();
        public List<MapDisplay> displays = new List<MapDisplay>();
        public List<MapHappening> happenings = new List<MapHappening>();

        /// The profile folder of the game whose id matches (case-insensitive): Automation/Projects/<Game>/game_map.json.
        public static string PathFor(string projectRoot, string game)
        {
            var dir = Path.Combine(projectRoot, "Automation", "Projects");
            if (!Directory.Exists(dir)) return null;
            var d = Directory.GetDirectories(dir).FirstOrDefault(x => string.Equals(Path.GetFileName(x), game, StringComparison.OrdinalIgnoreCase));
            return d == null ? null : Path.Combine(d, "game_map.json");
        }

        public static GameMap Load(string path) => File.Exists(path) ? JsonConvert.DeserializeObject<GameMap>(File.ReadAllText(path)) : null;

        public static string ToJson(GameMap m) =>
            JsonConvert.SerializeObject(m, Formatting.Indented, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }).Replace("\r\n", "\n") + "\n";

        /// The data facts that can be compared with the code, one per value: (section, id, value, status, from).
        /// Actions and unlock objects are keyed by their target, so another naming of the same thing still matches.
        public List<MapFact> Facts()
        {
            var f = new List<MapFact>();
            string TypeOf(string screen) => screens.FirstOrDefault(s => s.id == screen)?.type ?? screen;
            foreach (var s in screens) f.Add(new MapFact("screens", s.id, s.type, s.type, s.status, s.from));
            foreach (var a in actions) f.Add(new MapFact("actions", a.id, TypeOf(a.screen) + " " + a.path, a.method, a.status, a.from));
            foreach (var s in state) f.Add(new MapFact("state", s.key, s.path, s.path, s.status, s.from));
            foreach (var p in prefs) f.Add(new MapFact("prefs", p.key, p.value, p.value, p.status, p.from));
            foreach (var u in unlocks)
            {
                f.Add(new MapFact("unlocks", u.feature + " level", u.constant, u.constant, u.status, u.from));
                var t = TypeOf(u.screen);
                if (u.@lock != null) f.Add(new MapFact("unlocks", u.feature + " lock", t + " " + u.@lock, u.@lock, u.status, u.from));
                if (u.button != null) f.Add(new MapFact("unlocks", u.feature + " button", t + " " + u.button, u.button, u.status, u.from));
                if (u.label != null) f.Add(new MapFact("unlocks", u.feature + " label", t + " " + u.label, u.label, u.status, u.from));
            }
            if (roles != null)
            {
                // by what they point at (a screen type, "Type path" of a button), so another naming still matches
                string ActionOf(string id) { var a = actions.FirstOrDefault(x => x.id == id); return a == null ? id : TypeOf(a.screen) + " " + a.path; }
                if (roles.play != null) f.Add(new MapFact("roles", "play button", "play", ActionOf(roles.play), roles.status, roles.from));
                if (roles.gameplay != null) f.Add(new MapFact("roles", "gameplay screen", "gameplay", TypeOf(roles.gameplay), roles.status, roles.from));
                if (roles.win != null) f.Add(new MapFact("roles", "win popup", "win", TypeOf(roles.win), roles.status, roles.from));
                if (roles.winExit != null) f.Add(new MapFact("roles", "win popup exit", "winExit", ActionOf(roles.winExit), roles.status, roles.from));
                if (roles.lose != null) f.Add(new MapFact("roles", "lose popup", "lose", TypeOf(roles.lose), roles.status, roles.from));
                if (roles.loseRestart != null) f.Add(new MapFact("roles", "lose popup restart", "loseRestart", ActionOf(roles.loseRestart), roles.status, roles.from));
            }
            if (ads?.@switch != null) f.Add(new MapFact("ads", "ads switch", "switch", ads.@switch.path, ads.@switch.status, ads.@switch.from));
            if (ads?.toggle != null) f.Add(new MapFact("ads", "ads toggle", "toggle", ads.toggle.path, ads.toggle.status, ads.toggle.from));
            if (ads?.cooldown != null) f.Add(new MapFact("ads", "interstitial cooldown", "cooldown", ads.cooldown.constant, ads.cooldown.status, ads.cooldown.from));
            if (cheatPanel != null)
            {
                f.Add(new MapFact("cheatPanel", "type", "type", cheatPanel.type, cheatPanel.status, cheatPanel.from));
                f.Add(new MapFact("cheatPanel", "content", "content", cheatPanel.content, cheatPanel.status, cheatPanel.from));
                f.Add(new MapFact("cheatPanel", "template button", "template", cheatPanel.template, cheatPanel.status, cheatPanel.from));
            }
            if (save != null) f.Add(new MapFact("save", "level count", "levelCount", save.levelCount.ToString(), save.status, save.from));
            return f;
        }
    }

    public sealed class MapScreen { public string id, type, back, primary, status, from; }
    public sealed class MapAction { public string id, screen, path, method, status, from; }
    public sealed class MapState { public string key, path, type, when, status, from; }
    public sealed class MapPref { public string key, constant, value, type, status, from; public bool perLevel; [JsonProperty("default")] public int? defaultValue; }
    public sealed class MapUnlock { public string feature, constant, rule, screen, bar, @lock, button, label, labelFormat, tutorial, status, from; }
    public sealed class MapAds { [JsonProperty("switch")] public MapMember @switch; public MapPath toggle; public MapConst cooldown; }
    public sealed class MapPath { public string path, status, from; }
    /// The play button (an action on Home), the gameplay screen, the win popup and the action that leaves it (D-069).
    public sealed class MapRoles { public string play, gameplay, win, winExit, lose, loseRestart, status, from; }
    public sealed class MapMember { public string path, type, status, from; }
    public sealed class MapConst { public string constant, status, from; }
    public sealed class MapCheat { public string type, content, template, close, status, from; }
    public sealed class MapSave { public int levelCount; public string status, from; }
    public sealed class MapHook { public string id, what, where; }
    /// An expectation id as the Code Scanner names it ("tracking_plan:param:game_over.context") and the finding it fails on.
    public sealed class MapKnownBug { public string expectation, finding, what, from; }
    public sealed class MapLevelFact { public string word, read, screen, claim, status, from; }
    public sealed class MapStored { public string id, type, pref, root, read, status, from; }
    public sealed class MapEvent { public string name, param; public Dictionary<string, string> match; }
    /// kind: number | text (format "LEVEL {n}") | fraction (format "{n}/{_}", colour tags stripped) | icons (count the shown
    /// ones under path; "*" matches any name in one step) | switch (on = the object shown) | shown | none (save only)
    public sealed class MapDisplay { public string feature, name, screen, kind, path, zero, format, save, pref, status, from; public List<string> icons; public MapEvent @event; }
    /// by: button (an action id) | event (an event name) | cells (fossil | wrong) | popup (a screen id); if: "<feature>>0",
    /// "<feature>=N" or "<pref key>=N", read just before; judgeOn: the screen the readings are taken on; cancelOn: an event
    public sealed class MapHappening { public string word, by, what, @if, judgeOn, cancelOn, status, from; public bool comeBack; public Dictionary<string, string> eventMatch; }
    /// obfuscated (kit 0.2.0): the shipped game is obfuscated, so test builds must be too (CONTRACT-ENV-001); null = not checked
    public sealed class MapEnv { public string firebaseProject, status, from; public bool? obfuscated; }

    /// One comparable fact: Target is what it is about (a type, "Type path", a key), Value what the map says there.
    public sealed class MapFact
    {
        public string Section, Id, Target, Value, Status, From;
        public MapFact(string section, string id, string target, string value, string status, string from) { Section = section; Id = id; Target = target; Value = value; Status = status; From = from; }
    }

    // ---------------------------------------------------------------- the draft against the map (SIGNATURE_INDEX section 13)
    public enum MapVerdict { Found, Different, Missed, Extra }

    public sealed class MapCompareRow { public string section, id, verdict, map, draft, target; }

    public sealed class MapCompareResult
    {
        public List<MapCompareRow> rows = new List<MapCompareRow>();
        public int found, different, missed, extra, total;
        public Dictionary<string, int[]> bySection = new Dictionary<string, int[]>();   // section → [found, different, missed, extra]
        public int Percent => total == 0 ? 0 : (int)Math.Round(100.0 * found / total);
        public string Summary => $"the draft from the code found {found} of {total} ({Percent} %): {different} different, {missed} missed, {extra} extra";
    }

    public static class GameMapCompare
    {
        /// Found = the draft has the same target with the same value; Different = the same target, another value (or the
        /// same value at another target, for actions); Missed = only in the map; Extra = only in the draft.
        public static MapCompareResult Compare(GameMap map, GameMap draft)
        {
            var r = new MapCompareResult();
            var mine = map.Facts(); var theirs = draft.Facts();
            var used = new HashSet<MapFact>();
            foreach (var m in mine)
            {
                var same = theirs.FirstOrDefault(d => !used.Contains(d) && d.Section == m.Section && d.Target == m.Target && d.Value == m.Value)
                           ?? theirs.FirstOrDefault(d => !used.Contains(d) && d.Section == m.Section && m.Section != "actions" && m.Section != "unlocks" && d.Value == m.Value);
                if (same != null) { used.Add(same); Add(r, m, "found", same); continue; }
                var near = theirs.FirstOrDefault(d => !used.Contains(d) && d.Section == m.Section && d.Target == m.Target)
                           ?? (m.Section == "actions" ? theirs.FirstOrDefault(d => !used.Contains(d) && d.Section == "actions" && d.Value == m.Value && d.Target.Split(' ')[0] == m.Target.Split(' ')[0]) : null);
                if (near != null) { used.Add(near); Add(r, m, "different", near); continue; }
                Add(r, m, "missed", null);
            }
            foreach (var d in theirs.Where(d => !used.Contains(d)))
                Add(r, new MapFact(d.Section, d.Id, d.Target, null, null, null), "extra", d);
            r.total = mine.Count;
            return r;
        }

        static void Add(MapCompareResult r, MapFact m, string verdict, MapFact d)
        {
            r.rows.Add(new MapCompareRow { section = m.Section, id = m.Id, verdict = verdict, map = m.Value, draft = d?.Value, target = m.Target });
            if (!r.bySection.TryGetValue(m.Section, out var c)) r.bySection[m.Section] = c = new int[4];
            switch (verdict) { case "found": r.found++; c[0]++; break; case "different": r.different++; c[1]++; break; case "missed": r.missed++; c[2]++; break; default: r.extra++; c[3]++; break; }
        }

        public static string ToMarkdown(MapCompareResult r, GameMapCheck check)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"# Game map · {check.Summary} · {r.Summary}");
            sb.AppendLine();
            sb.AppendLine("## Every entry of the map exists in the code");
            foreach (var x in check.rows.Where(x => !x.ok)) sb.AppendLine($"- NOT FOUND {x.section} {x.id}: {x.detail}");
            if (check.rows.All(x => x.ok)) sb.AppendLine($"All {check.rows.Count} entries resolve (types, member paths, methods, constants, GameObject paths).");
            sb.AppendLine();
            sb.AppendLine("## The draft from the code alone, against the map");
            sb.AppendLine("| Section | Found | Different | Missed | Extra |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var kv in r.bySection) sb.AppendLine($"| {kv.Key} | {kv.Value[0]} | {kv.Value[1]} | {kv.Value[2]} | {kv.Value[3]} |");
            sb.AppendLine();
            sb.AppendLine("| Section | Entry | Result | The map | The draft |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var x in r.rows.Where(x => x.verdict != "found")) sb.AppendLine($"| {x.section} | {x.id} | {x.verdict} | {x.map} | {x.draft} |");
            return sb.ToString();
        }
    }
}
#endif
