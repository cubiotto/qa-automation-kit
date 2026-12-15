using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace QA.Automation
{
    // The expectation editor's logic (WP-V3, SIGNATURE_INDEX section 3.5). No Unity call: the Specs tab, the console
    // and the SELF tests all edit through SpecEdit. Nothing here reads the live game (RULES R15.3, D-037).

    public enum SpecFieldKind { Text, Name, Int, OptInt, Bool, Choice, Rule, Action, TextList, EventName }   // EventName: a Name where {N} stands for a part built at runtime (WP-PICK)
    public enum SpecNodeKind { Object, List, Map }

    public sealed class SpecField
    {
        public string Key, Label, Help, Default = "";
        public SpecFieldKind Kind;
        public string[] Choices;
        public bool Required;
        public int? Min, Max;                             // whole numbers only (Test settings, D-076)
        public SpecField(string key, SpecFieldKind kind, string label = null, bool required = false, string[] choices = null, string help = null, string dflt = "")
        { Key = key; Kind = kind; Label = label ?? key; Required = required; Choices = choices; Help = help; Default = dflt; }
    }

    public sealed class SpecNode
    {
        public string Key, Label, KeyField;              // KeyField: the field that names an item (lists)
        public SpecNodeKind Kind;
        public List<SpecField> Fields = new List<SpecField>();
        public List<SpecNode> Children = new List<SpecNode>();
        public SpecField ValueField;                     // a map of plain values (flags: name → rule)
        public bool Stamp;                               // a changed item gets source = "owner <date>"
        public SpecNode Child(string key) => Children.FirstOrDefault(c => c.Key == key);
        public SpecField Field(string key) => Fields.FirstOrDefault(f => f.Key == key);
    }

    public static class SpecSchema
    {
        public static readonly string[] Types = { "", "string", "long", "double", "bool" };
        public static readonly string[] States = { "hidden", "visible", "locked", "usable", "shown", "disabled", "none" };
        public static readonly string[] Names = { "tracking_plan", "unlock_flow", "iap_spec", "test_settings" };

        static SpecNode List(string key, string label, string keyField, bool stamp, params object[] parts)
        {
            var n = new SpecNode { Key = key, Label = label, KeyField = keyField, Kind = SpecNodeKind.List, Stamp = stamp };
            foreach (var p in parts) { if (p is SpecField f) n.Fields.Add(f); else if (p is SpecNode c) n.Children.Add(c); }
            return n;
        }

        public static SpecNode For(string spec)
        {
            var root = new SpecNode { Key = spec, Label = spec, Kind = SpecNodeKind.Object };
            switch (spec)
            {
                // WP-UX: the labels are the QA words of UX_AUDIT section 3.5 (the keys and codes stay as they are)
                case "tracking_plan":
                    root.Children.Add(List("events", "Events", "name", false,
                        new SpecField("name", SpecFieldKind.EventName, "Event name", true),
                        new SpecField("description", SpecFieldKind.Text, "What it means"),
                        List("params", "Parameters", "name", true,
                            new SpecField("name", SpecFieldKind.Name, "Parameter", true),
                            new SpecField("required", SpecFieldKind.Bool, "Must be sent", dflt: "true"),
                            new SpecField("type", SpecFieldKind.Choice, "Value type", choices: Types),
                            new SpecField("rule", SpecFieldKind.Rule, "Expected value"),
                            new SpecField("description", SpecFieldKind.Text, "What it means"),
                            new SpecField("source", SpecFieldKind.Text, "Where this comes from"),
                            List("conditions", "Special cases", null, false,
                                new SpecField("when.param", SpecFieldKind.Name, "When this parameter", true),
                                new SpecField("when.equals", SpecFieldKind.Text, "is", true),
                                new SpecField("then", SpecFieldKind.Rule, "expect", true)))));
                    root.Children.Add(List("scenarios", "Test cases", "id", false,
                        new SpecField("id", SpecFieldKind.Text, "Test case id", true),
                        new SpecField("title", SpecFieldKind.Text, "Name"),
                        new SpecField("fixture", SpecFieldKind.Text, "Start state", help: "level_N_first_play = a level played for the first time · fresh_install = a fresh install · empty = the game as it is"),
                        new SpecField("note", SpecFieldKind.Text, "Note"),
                        List("steps", "Steps", "step", false,
                            new SpecField("step", SpecFieldKind.Text, "Step number", true),
                            new SpecField("action", SpecFieldKind.Action, "What to do", true, help: "level.load N (start a level) · level.win · level.lose · level.restart · level.resume · home.back · app.unfocus (leave the app) · app.focus (come back) · app.relaunch · wait s · booster.use · ad.watch · iap.buy · tutorial.complete"),
                            List("expects", "Expected events", null, false,
                                new SpecField("event", SpecFieldKind.EventName, "Event", true),
                                new SpecField("param", SpecFieldKind.Text, "Parameter (empty = the event itself)"),
                                new SpecField("rule", SpecFieldKind.Rule, "Expected value"),
                                new SpecField("note", SpecFieldKind.Text, "Note")))));
                    break;
                case "unlock_flow":
                    root.Children.Add(List("unlocks", "Feature unlocks", "feature", true,
                        new SpecField("feature", SpecFieldKind.Text, "Feature", true),
                        new SpecField("unlockLevel", SpecFieldKind.Int, "Unlocks at level", true, dflt: "1"),
                        new SpecField("untilLevel", SpecFieldKind.OptInt, "Last level (empty = no end)"),
                        new SpecField("before", SpecFieldKind.Choice, "Before it unlocks", choices: States, dflt: "locked"),
                        new SpecField("after", SpecFieldKind.Choice, "After it unlocks", choices: States, dflt: "usable"),
                        new SpecField("lockedLabel", SpecFieldKind.Text, "Text on the lock"),
                        new SpecField("tutorial", SpecFieldKind.Text, "Tutorial when it unlocks"),
                        new SpecField("source", SpecFieldKind.Text, "Where this comes from"),
                        new SpecField("note", SpecFieldKind.Text, "Note")));
                    break;
                case "iap_spec":
                    root.Children.Add(List("products", "Products", "id", true,
                        new SpecField("id", SpecFieldKind.Text, "Product id", true),
                        new SpecField("type", SpecFieldKind.Choice, "Store type", choices: new[] { "NonConsumable", "Consumable", "Subscription" }, dflt: "NonConsumable"),
                        new SpecField("payout", SpecFieldKind.Text, "What the player gets"),
                        new SpecField("title", SpecFieldKind.Text, "Name in the store"),
                        new SpecField("priceRule", SpecFieldKind.Rule, "Expected price", dflt: "regex:.+"),
                        new SpecField("source", SpecFieldKind.Text, "Where this comes from")));
                    root.Children.Add(List("entryPoints", "Places to buy", "screen", true,
                        new SpecField("screen", SpecFieldKind.Text, "Screen", true),
                        new SpecField("path", SpecFieldKind.Text, "Buy button"),
                        new SpecField("product", SpecFieldKind.Text, "Product"),
                        new SpecField("reachableByPlayer", SpecFieldKind.Choice, "A player can get there", choices: new[] { "yes", "no" }, dflt: "yes"),
                        new SpecField("source", SpecFieldKind.Text, "Where this comes from"),
                        new SpecField("note", SpecFieldKind.Text, "Note")));
                    root.Children.Add(new SpecNode
                    {
                        Key = "outcomes", Label = "Purchase results", Kind = SpecNodeKind.Map, Stamp = true,
                        Fields = { new SpecField("notice", SpecFieldKind.Text, "Message shown (\\n = new line)"), new SpecField("events", SpecFieldKind.TextList, "Tracking events sent (comma-separated)"),
                                   new SpecField("source", SpecFieldKind.Text, "Where this comes from"), new SpecField("note", SpecFieldKind.Text, "Note") },
                        Children = { new SpecNode { Key = "flags", Label = "Flags", Kind = SpecNodeKind.Map, ValueField = new SpecField("value", SpecFieldKind.Rule, "Expected value", true) } },
                    });
                    root.Children.Add(new SpecNode
                    {
                        Key = "adsWithRemoveAds", Label = "Ads once Remove Ads is owned", Kind = SpecNodeKind.Object, Stamp = true,
                        Fields = { new SpecField("interstitial", SpecFieldKind.Choice, "Full-screen ads", choices: new[] { "blocked", "shown" }),
                                   new SpecField("banner", SpecFieldKind.Choice, "Banner", choices: new[] { "hidden", "shown" }),
                                   new SpecField("knownIssue", SpecFieldKind.Text, "Known bug"), new SpecField("source", SpecFieldKind.Text, "Where this comes from") },
                    });
                    break;
                case "test_settings":
                    // step 4b-a (D-076). No stamp on the settings: the sheet has no Source for them, and a value only the
                    // phone kept would make Sync's round trip differ
                    root.Children.Add(new SpecNode
                    {
                        Key = "settings", Label = "Settings", Kind = SpecNodeKind.Object,
                        Fields = { new SpecField("levelsFrom", SpecFieldKind.OptInt, "Every level: first level to play", help: "empty = the first of your Levels list") { Min = 1, Max = 9999 },
                                   new SpecField("levelsTo", SpecFieldKind.OptInt, "Every level: last level to play", help: "empty = the last of your Levels list") { Min = 1, Max = 9999 },
                                   new SpecField("awaySec", SpecFieldKind.OptInt, "Seconds away when a test leaves the app", help: "1 to 120; empty = 5") { Min = 1, Max = 120 },
                                   new SpecField("levelOpenSec", SpecFieldKind.OptInt, "Seconds to wait for a level to open", help: "3 to 300; empty = 15") { Min = 3, Max = 300 },
                                   new SpecField("winPopupSec", SpecFieldKind.OptInt, "Seconds to wait for the win popup", help: "3 to 300; empty = 15") { Min = 3, Max = 300 },
                                   new SpecField("stepEventSec", SpecFieldKind.OptInt, "Seconds to wait for a step's event", help: "3 to 300; empty = 15") { Min = 3, Max = 300 } },
                    });
                    root.Children.Add(List("off", "Tests switched off", "test", true,
                        new SpecField("test", SpecFieldKind.Text, "Test", true, help: "a test (TRK-TC-S6-booster), all cases of a template (TRK-TC, LVL-PLAY), or a set for Run all (LVL); not a self-check"),
                        new SpecField("title", SpecFieldKind.Text, "Name"),
                        new SpecField("note", SpecFieldKind.Text, "Why it is off"),
                        new SpecField("source", SpecFieldKind.Text, "Who switched it off")));
                    break;
                default: return null;
            }
            return root;
        }

        static readonly Regex s_name = new Regex(@"^[A-Za-z][A-Za-z0-9_]{0,39}$", RegexOptions.CultureInvariant);
        static readonly Regex s_action = new Regex(@"^(level\.load|level\.win|level\.lose|level\.restart|level\.resume|level\.abandon|home\.back|app\.unfocus|app\.focus|app\.background|app\.foreground|app\.relaunch|wait|booster\.use|ad\.watch|iap\.buy|tutorial\.complete)(\s+\S+)?$", RegexOptions.CultureInvariant);

        static string InRange(SpecField f, int v) =>
            (f.Min != null && v < f.Min) || (f.Max != null && v > f.Max) ? $"a whole number from {f.Min?.ToString() ?? "any"} to {f.Max?.ToString() ?? "any"}" : null;

        /// Null when `text` is a valid value for the field, else what is wrong (plain words, for the owner).
        public static string Check(SpecField f, string text)
        {
            text = text ?? "";
            if (f.Required && text.Trim().Length == 0) return f.Label + " can't be empty";
            if (text.Trim().Length == 0) return null;
            switch (f.Kind)
            {
                case SpecFieldKind.Name: return s_name.IsMatch(text) ? null : "a Firebase name: starts with a letter, then letters, digits or _, at most 40";
                case SpecFieldKind.EventName: return s_name.IsMatch(EventNames.Concrete(text)) ? null : "a Firebase name: starts with a letter, then letters, digits or _, at most 40 ({N} = a number the game adds)";
                case SpecFieldKind.Int: return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var iv) ? InRange(f, iv) : "a whole number, e.g. 3";
                case SpecFieldKind.OptInt: return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ov) ? InRange(f, ov) : "a whole number, or empty for none";
                case SpecFieldKind.Bool: return ParseBool(text) != null ? null : "true or false";
                case SpecFieldKind.Choice: return f.Choices.Contains(text) ? null : "one of: " + string.Join(", ", f.Choices.Select(c => c.Length == 0 ? "(empty)" : c));
                case SpecFieldKind.Rule: return RuleEvaluator.Check(text);
                case SpecFieldKind.Action: return s_action.IsMatch(text.Trim()) ? null : "unknown action (level.load N, level.win, app.unfocus, home.back, …)";
                default: return null;
            }
        }

        public static bool? ParseBool(string t)
        {
            switch ((t ?? "").Trim().ToLowerInvariant()) { case "true": case "yes": case "1": return true; case "false": case "no": case "0": return false; default: return null; }
        }

        /// The value as the JSON file stores it.
        public static JToken ToJson(SpecField f, string text)
        {
            text = text ?? "";
            switch (f.Kind)
            {
                case SpecFieldKind.Int: return int.Parse(text, CultureInfo.InvariantCulture);
                case SpecFieldKind.OptInt: return text.Trim().Length == 0 ? JValue.CreateNull() : new JValue(int.Parse(text, CultureInfo.InvariantCulture));
                case SpecFieldKind.Bool: return ParseBool(text) ?? false;
                case SpecFieldKind.TextList: return new JArray(text.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0));
                case SpecFieldKind.Text: return text.Replace("\\n", "\n");
                default: return text;
            }
        }

        /// The value as the editor shows it.
        public static string ToText(SpecField f, JToken t)
        {
            if (t == null || t.Type == JTokenType.Null) return "";
            switch (f.Kind)
            {
                case SpecFieldKind.Bool: return t.Type == JTokenType.Boolean ? ((bool)t ? "true" : "false") : t.ToString();
                case SpecFieldKind.TextList: return t is JArray a ? string.Join(", ", a.Select(x => x.ToString())) : t.ToString();
                case SpecFieldKind.Text: return t.Type == JTokenType.String ? ((string)t).Replace("\n", "\\n") : t.ToString();
                default: return t.Type == JTokenType.String ? (string)t : t.ToString(Newtonsoft.Json.Formatting.None);
            }
        }
    }

    /// Where a path points: the node, the item (list/map entry or object), and the field when there is one.
    public sealed class SpecTarget
    {
        public SpecNode Node; public JObject Item; public JContainer Container; public string MapKey;
        public SpecField Field; public string Error;
        public bool IsField => Field != null;
    }

    /// A working copy of one spec. Changes stay in memory until Save; Save refuses while anything is invalid.
    public sealed class SpecEdit
    {
        public string Name { get; }
        public SpecNode Schema { get; }
        public JObject Doc { get; private set; }
        public bool Dirty { get; private set; }
        public string LastSaved { get; private set; }
        public static Func<DateTime> Today = () => DateTime.Now;
        /// Text for loading a spec (SpecStore.Json by default; SELF tests use an inline document).
        public Func<string, JObject> Loader = SpecStore.Json;
        public Func<string, JObject, string, int> Saver = SpecStore.Save;
        /// Drops cached copies so Discard re-reads the file (e.g. after Push-Specs.ps1).
        public Action<string> Refresh = n => SpecStore.Invalidate(n);
        /// The spec text in use now (WP-UX step 7): Save refuses when it changed since the working copy was loaded,
        /// e.g. Sync on the PC sent a new copy while the owner was editing. SELF tests replace it.
        public Func<string, string> Current = n => SpecStore.Text(n);
        string m_baseText;

        static readonly Dictionary<string, SpecEdit> s_open = new Dictionary<string, SpecEdit>();

        public SpecEdit(string name, JObject doc = null)
        {
            Name = name; Schema = SpecSchema.For(name);
            if (Schema == null) throw new ArgumentException($"no editor schema for '{name}' (known: {string.Join(", ", SpecSchema.Names)})");
            Doc = doc;
        }

        /// The shared working copy (the tab and the console edit the same one).
        public static SpecEdit Open(string name)
        {
            if (!s_open.TryGetValue(name, out var e)) { e = new SpecEdit(name); s_open[name] = e; }
            if (e.Doc == null) e.Reload();
            else if (!e.Dirty && e.Current != null && e.Current(name) != e.m_baseText) e.Reload();   // a new copy, nothing unsaved
            return e;
        }

        /// True when the copy in use is no longer the one this working copy was loaded from.
        public bool NewCopyArrived { get { SpecStore.PollForNewCopies(true); return Current != null && m_baseText != null && Current(Name) != m_baseText; } }

        public static void Forget(string name) => s_open.Remove(name);

        public void Reload()
        {
            Doc = Loader(Name) ?? new JObject { ["schema"] = "qa-spec/1.0", ["spec"] = Name };
            m_baseText = Current?.Invoke(Name);
            Dirty = false;
        }

        public void Discard() { Refresh?.Invoke(Name); Reload(); }

        // ---------------------------------------------------------------- paths

        /// "events[game_over].params[context].rule" → segments ("events","game_over"), ("params","context"), ("rule",null).
        public static List<(string name, string key)> Parse(string path)
        {
            var r = new List<(string, string)>(); var sb = new StringBuilder(); string key = null; int i = 0;
            path = (path ?? "").Trim();
            while (i < path.Length)
            {
                char c = path[i];
                if (c == '[')
                {
                    int close = path.IndexOf(']', i);
                    if (close < 0) throw new FormatException("missing ] in " + path);
                    key = path.Substring(i + 1, close - i - 1); i = close + 1; continue;
                }
                if (c == '.') { r.Add((sb.ToString(), key)); sb.Clear(); key = null; i++; continue; }
                sb.Append(c); i++;
            }
            if (sb.Length > 0 || key != null) r.Add((sb.ToString(), key));
            return r;
        }

        public SpecTarget Resolve(string path, bool create = false)
        {
            var t = new SpecTarget { Node = Schema, Item = Doc };
            List<(string name, string key)> segs;
            try { segs = Parse(path); } catch (FormatException e) { t.Error = e.Message; return t; }
            for (int i = 0; i < segs.Count; i++)
            {
                var (name, key) = segs[i];
                var child = t.Node.Child(name);
                if (child == null)
                {
                    // the rest names a field of the current item (it may contain dots: when.param)
                    var fieldKey = string.Join(".", segs.Skip(i).Select(s => s.name));
                    var f = t.Node.Field(fieldKey);
                    if (f == null || segs.Skip(i).Any(s => s.key != null)) { t.Error = $"'{name}' is not a part of {t.Node.Label} (parts: {string.Join(", ", t.Node.Children.Select(c => c.Key).Concat(t.Node.Fields.Select(x => x.Key)))})"; return t; }
                    t.Field = f; return t;
                }
                var token = t.Item[name];
                t.Node = child;
                if (child.Kind == SpecNodeKind.Object)
                {
                    if (!(token is JObject o)) { o = new JObject(); if (create) t.Item[name] = o; }            // reading never adds sections
                    t.Item = o; t.Container = null;
                    if (key != null) { t.Error = $"{child.Label} has no items"; return t; }
                    continue;
                }
                if (token == null) { token = child.Kind == SpecNodeKind.List ? (JToken)new JArray() : new JObject(); if (create) t.Item[name] = token; }
                t.Container = (JContainer)token;
                if (key == null)
                {
                    if (i != segs.Count - 1) { t.Error = $"{child.Label}: say which item, e.g. {name}[{(child.KeyField != null ? "<" + child.KeyField + ">" : "#0")}]"; return t; }
                    t.Item = null; return t;                                         // the list itself
                }
                if (child.Kind == SpecNodeKind.Map)
                {
                    var map = (JObject)token;
                    if (child.ValueField != null)
                    {
                        if (i != segs.Count - 1) { t.Error = "a flag has no parts"; return t; }
                        t.Item = map; t.MapKey = key; t.Field = child.ValueField; return t;
                    }
                    if (!(map[key] is JObject entry)) { t.Error = $"{child.Label} has no '{key}' (has: {string.Join(", ", map.Properties().Select(p => p.Name))})"; return t; }
                    t.Item = entry; t.MapKey = key; continue;
                }
                var arr = (JArray)token;
                JObject item = null;
                if (key.StartsWith("#") && int.TryParse(key.Substring(1), out var idx)) item = idx >= 0 && idx < arr.Count ? arr[idx] as JObject : null;
                else if (child.KeyField != null) item = arr.OfType<JObject>().FirstOrDefault(x => (string)x[child.KeyField] == key);
                if (item == null) { t.Error = $"{child.Label} has no '{key}'{(child.KeyField != null ? $" (by {child.KeyField}: {string.Join(", ", arr.OfType<JObject>().Select(x => (string)x[child.KeyField]).Take(12))})" : " (use #0, #1, …)")}"; return t; }
                t.Item = item;
            }
            return t;
        }

        public string Get(string path)
        {
            var t = Resolve(path);
            if (t.Error != null) return "error: " + t.Error;
            if (t.IsField) return SpecSchema.ToText(t.Field, t.MapKey != null && t.Node.ValueField != null ? t.Item[t.MapKey] : Value(t.Item, t.Field.Key));
            if (t.Item == null) return $"{t.Node.Label}: {Count(t.Container)} item(s)";
            return Summary(t.Node, t.Item);
        }

        static int Count(JContainer c) => c is JArray a ? a.Count : c is JObject o ? o.Count : 0;

        internal static JToken Value(JObject item, string key)
        {
            JToken cur = item;
            foreach (var part in key.Split('.')) { cur = (cur as JObject)?[part]; if (cur == null) return null; }
            return cur;
        }

        static void SetValue(JObject item, string key, JToken v)
        {
            var parts = key.Split('.'); var cur = item;
            for (int i = 0; i < parts.Length - 1; i++) { if (!(cur[parts[i]] is JObject o)) { o = new JObject(); cur[parts[i]] = o; } cur = o; }
            cur[parts.Last()] = v;
        }

        /// Null when `text` could be written at `path`, else why not. Nothing is changed.
        public string Check(string path, string text)
        {
            var t = Resolve(path);
            if (t.Error != null) return t.Error;
            if (!t.IsField) return "not a field: " + path;
            var err = SpecSchema.Check(t.Field, text);
            if (err != null) return err;
            if (t.Node.KeyField == t.Field.Key && t.Container is JArray arr && arr.OfType<JObject>().Any(x => x != t.Item && (string)x[t.Field.Key] == text))
                return $"another item already has {t.Field.Label} '{text}'";
            return null;
        }

        /// Writes the value when it is valid; returns the error otherwise (and changes nothing).
        public string Set(string path, string text)
        {
            var err = Check(path, text);
            if (err != null) return err;
            var t = Resolve(path, create: true);
            var v = SpecSchema.ToJson(t.Field, text);
            if (t.MapKey != null && t.Node.ValueField != null) t.Item[t.MapKey] = v;
            else
            {
                SetValue(t.Item, t.Field.Key, v);
                if (t.Field.Key == "rule" && t.Item["ruleOrigin"] != null) t.Item["ruleOrigin"] = "owner";
            }
            if (t.Field.Key != "source") StampOwner(path);
            if (t.Item != null && t.Item["checkByHand"] != null) t.Item.Remove("checkByHand");   // WP-PICK: an edit is a check by hand
            Dirty = true;
            return null;
        }

        // ---------------------------------------------------------------- WP-PICK: events from the game code (D-063, D-064)

        /// Adds a catalog event to the tracking events: an unticked one is ticked again as it was (D-064); a new one gets
        /// the catalog's prefill, its values marked "from the code, check by hand". Returns the event's path.
        public string AddFromCatalog(CatalogEvent c)
        {
            if (Name != "tracking_plan") throw new ArgumentException("events from the game code go into tracking_plan");
            if (!(Doc["events"] is JArray events)) Doc["events"] = events = new JArray();
            var existing = events.OfType<JObject>().FirstOrDefault(x => (string)x["name"] == c.name);
            if (existing != null) { existing.Remove("notTested"); Dirty = true; return $"events[{c.name}]"; }
            var item = c.prefill != null ? (JObject)c.prefill.DeepClone() : new JObject { ["name"] = c.name, ["params"] = new JArray() };
            item["row"] = "code (picked on the device)";
            if (item["params"] is JArray ps) foreach (var p in ps.OfType<JObject>()) p["row"] = "code (picked on the device)";
            events.Add(item);
            Dirty = true;
            return $"events[{c.name}]";
        }

        /// Tested: Yes / No. No keeps every row as it is (the Live Check and the code checks stay quiet about it).
        public void SetTested(string eventName, bool tested)
        {
            var e = (Doc["events"] as JArray)?.OfType<JObject>().FirstOrDefault(x => (string)x["name"] == eventName) ?? throw new ArgumentException("no event " + eventName);
            if (tested) e.Remove("notTested"); else e["notTested"] = true;
            Dirty = true;
        }

        /// "Looks right": a value from the code is confirmed by a QA (the mark goes; the source stays code@…).
        public void Confirm(string path)
        {
            var t = Resolve(path);
            if (t.Error != null) throw new ArgumentException(t.Error);
            if (t.Item == null || t.IsField) throw new ArgumentException(path + " is not a parameter or an event");
            if (t.Item["checkByHand"] == null) return;
            t.Item.Remove("checkByHand");
            Dirty = true;
        }

        public static bool Marked(JObject item) => item != null && item["checkByHand"] != null && item["checkByHand"].Type == JTokenType.Boolean && (bool)item["checkByHand"];
        public static bool NotTested(JObject item) => item != null && item["notTested"] != null && item["notTested"].Type == JTokenType.Boolean && (bool)item["notTested"];

        /// The values from the code still to check in this working copy (as TrackingPlanSpec.ToCheck counts them).
        public int ToCheckCount() =>
            (Doc?["events"] as JArray)?.OfType<JObject>().Where(e => !NotTested(e))
                .Sum(e => e["params"] is JArray ps && ps.Count > 0 ? ps.OfType<JObject>().Count(Marked) : Marked(e) ? 1 : 0) ?? 0;

        void StampOwner(string path)
        {
            // the innermost item on the path whose node stamps gets source = "owner <date>" (RULES R15.3)
            var segs = Parse(path);
            for (int n = segs.Count; n > 0; n--)
            {
                var prefix = string.Join(".", segs.Take(n).Select(s => s.name + (s.key != null ? "[" + s.key + "]" : "")));
                var t = Resolve(prefix);
                if (t.Error == null && !t.IsField && t.Item != null && t.Node.Stamp && t.Node.ValueField == null)
                { t.Item["source"] = "owner " + Today().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); return; }
            }
        }

        /// Adds an item to the list (or map) at `path`; returns its path. For a map, `key` names the entry.
        public string Add(string path, string key = null)
        {
            var t = Resolve(path, create: true);
            if (t.Error != null) throw new ArgumentException(t.Error);
            if (t.Item != null || t.Container == null) throw new ArgumentException(path + " is not a list");
            var node = t.Node;
            if (node.Kind == SpecNodeKind.Map)
            {
                var map = (JObject)t.Container;
                key = string.IsNullOrWhiteSpace(key) ? Unique("new", k => map[k] != null) : key.Trim();
                if (map[key] != null) throw new ArgumentException($"{node.Label} already has '{key}'");
                map[key] = node.ValueField != null ? (JToken)"any" : Defaults(node);
                Dirty = true;
                return $"{path}[{key}]";
            }
            var arr = (JArray)t.Container;
            var item = Defaults(node);
            string k2 = null;
            if (node.KeyField != null)
            {
                var kf = node.Field(node.KeyField);
                k2 = kf.Kind == SpecFieldKind.Name || kf.Kind == SpecFieldKind.EventName || kf.Key == "step"
                    ? (kf.Key == "step" ? (arr.Count + 1).ToString(CultureInfo.InvariantCulture) : Unique("new_" + (node.Key.TrimEnd('s')), k => arr.OfType<JObject>().Any(x => (string)x[node.KeyField] == k)))
                    : Unique("new", k => arr.OfType<JObject>().Any(x => (string)x[node.KeyField] == k));
                item[node.KeyField] = k2;
            }
            if (node.Stamp) item["source"] = "owner " + Today().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            item["row"] = "owner (device editor)";
            // WP-PICK: an event's own mark and source only exist while it has no params (the sheet has no cell for them)
            if (node.Key == "params" && arr.Parent is JProperty jp && jp.Parent is JObject ev) { ev.Remove("checkByHand"); ev.Remove("source"); }
            arr.Add(item);
            Dirty = true;
            return $"{path}[{(k2 ?? "#" + (arr.Count - 1))}]";
        }

        static string Unique(string stem, Func<string, bool> taken) { for (int i = 1; ; i++) { var k = stem + "_" + i; if (!taken(k)) return k; } }

        static JObject Defaults(SpecNode node)
        {
            var o = new JObject();
            foreach (var f in node.Fields)
            {
                if (f.Required && f.Default == "" && f.Kind != SpecFieldKind.Int) continue;
                if (f.Default == "" && !(f.Kind == SpecFieldKind.Choice || f.Kind == SpecFieldKind.Bool)) continue;
                SetValue(o, f.Key, SpecSchema.ToJson(f, f.Default == "" && f.Kind == SpecFieldKind.Bool ? "false" : f.Default));
            }
            foreach (var c in node.Children) o[c.Key] = c.Kind == SpecNodeKind.List ? (JToken)new JArray() : new JObject();
            return o;
        }

        public void Remove(string path)
        {
            var t = Resolve(path);
            if (t.Error != null) throw new ArgumentException(t.Error);
            if (t.IsField && t.Node.ValueField == null) throw new ArgumentException(path + " is a field, not an item");
            if (t.MapKey != null) ((JObject)t.Container ?? t.Item).Remove(t.MapKey);
            else if (t.Item != null && t.Item.Parent != null) t.Item.Remove();
            else throw new ArgumentException(path + " is not an item");
            Dirty = true;
        }

        // ---------------------------------------------------------------- whole document

        /// Every problem in the working copy, as "path: what is wrong". Empty = it can be saved.
        public List<string> ValidateAll()
        {
            var r = new List<string>();
            Walk(Schema, Doc, "", r);
            return r;
        }

        void Walk(SpecNode node, JObject item, string path, List<string> r)
        {
            foreach (var f in node.Fields)
            {
                var text = SpecSchema.ToText(f, Value(item, f.Key));
                var err = SpecSchema.Check(f, text);
                if (err != null) r.Add($"{Join(path, f.Key)}: {err}");
            }
            foreach (var c in node.Children)
            {
                var token = item[c.Key];
                if (token == null) continue;
                var cpath = Join(path, c.Key);
                if (c.Kind == SpecNodeKind.Object) { if (token is JObject o) Walk(c, o, cpath, r); continue; }
                if (c.Kind == SpecNodeKind.Map && token is JObject map)
                {
                    foreach (var p in map.Properties())
                    {
                        if (c.ValueField != null) { var err = SpecSchema.Check(c.ValueField, SpecSchema.ToText(c.ValueField, p.Value)); if (err != null) r.Add($"{cpath}[{p.Name}]: {err}"); }
                        else if (p.Value is JObject e) Walk(c, e, $"{cpath}[{p.Name}]", r);
                    }
                    continue;
                }
                if (!(token is JArray arr)) continue;
                var seen = new HashSet<string>();
                for (int i = 0; i < arr.Count; i++)
                {
                    if (!(arr[i] is JObject e)) continue;
                    var k = c.KeyField != null ? (string)e[c.KeyField] : null;
                    if (k != null && !seen.Add(k)) r.Add($"{cpath}[{k}]: two items have {c.KeyField} '{k}'");
                    Walk(c, e, $"{cpath}[{(k ?? "#" + i)}]", r);
                }
            }
        }

        static string Join(string a, string b) => a.Length == 0 ? b : a + "." + b;

        /// Saves through SpecStore (revision + 1, the previous file to history). Refused while anything is invalid.
        public int Save(string editedBy, out string error)
        {
            if (NewCopyArrived)
            {
                error = "Not saved: a new copy of these expected results came from the PC while you were editing, and saving would overwrite it. "
                      + "Your change is still on screen. Tap Undo my changes to load the new copy, then make your change again.";
                QALog.Warn("spec", $"{Name}: save refused, a new copy arrived while editing (the PC's Sync)");
                return -1;
            }
            var problems = ValidateAll();
            if (problems.Count > 0) { error = $"not saved: {problems.Count} problem(s), first: {problems[0]}"; return -1; }
            var rev = Saver(Name, (JObject)Doc.DeepClone(), editedBy);
            LastSaved = $"r{rev} by {editedBy}";
            error = null;
            Reload();
            return rev;
        }

        /// One line for a list row.
        public static string Summary(SpecNode node, JObject item)
        {
            if (item == null) return "";
            var key = node.KeyField != null ? (string)item[node.KeyField] : null;
            var parts = node.Fields.Where(f => f.Key != node.KeyField && f.Key != "description" && f.Key != "source" && f.Key != "note")
                .Select(f => (f, v: SpecSchema.ToText(f, Value(item, f.Key)))).Where(x => x.v.Length > 0).Take(4)
                .Select(x => x.f.Kind == SpecFieldKind.Bool ? (x.v == "true" ? x.f.Label.ToLowerInvariant() : "not " + x.f.Label.ToLowerInvariant()) : x.v);
            var kids = node.Children.Select(c => item[c.Key] is JContainer cc && Count(cc) > 0 ? $"{Count(cc)} {c.Key}" : null).Where(s => s != null);
            return string.Join(" · ", new[] { key }.Concat(parts).Concat(kids).Where(s => !string.IsNullOrEmpty(s)));
        }
    }
}
