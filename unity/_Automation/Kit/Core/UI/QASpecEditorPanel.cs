using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace QA.Automation
{
    /// "Expected results" (WP-V3; revamped in WP-UX, D-059): the owner changes what the game should do, on the phone.
    /// What to change → lists → one item → its fields, all driven by SpecSchema, so one screen edits every spec file.
    /// Words are QA terms (UX_AUDIT section 3.5): Must be sent Yes / No, Value type Text / Whole number / …, and an
    /// expected value is picked by kind, then typed (the rule picker, RuleKinds), with the sentence it means under it.
    /// A bad value stays red and is never written, so it can't be saved (RULES R15.3). Codes (rule text, sheet rows)
    /// are folded under Technical details.
    internal static class QASpecEditorPanel
    {
        const string Module = "specs";
        static RectTransform s_list;
        static Text s_crumb, s_status;
        static Button s_back, s_save, s_discard, s_check, s_reset;
        static string s_spec;                                               // null = what to change
        static string s_path = "";                                          // "" = the spec's top level
        static string s_message;
        static readonly Dictionary<string, string> s_pending = new Dictionary<string, string>();       // path → invalid text
        static readonly Dictionary<string, RuleChoice> s_choice = new Dictionary<string, RuleChoice>(); // path → the picker's working choice
        static readonly HashSet<string> s_moreKinds = new HashSet<string>();
        static bool s_technical;
        static bool s_catalog;                                              // WP-PICK: the list of events in the game code
        static float s_confirmUntil; static string s_confirmWhat;

        public static GameObject Build(RectTransform body)
        {
            var tab = QAUi.Child(body, "ExpectedTab"); QAUi.Stretch(tab);

            var top = QAUi.Child(tab, "Top"); QAUi.TopBand(top, 0, 90, 0, 0);
            var crumb = QAUi.Child(top, "Crumb"); QAUi.Columns(crumb, 0f, 0.74f, 6);
            s_crumb = QAUi.Label(crumb, "", 32, TextAnchor.MiddleLeft, QAUi.Link);
            var back = QAUi.Child(top, "Back"); QAUi.Columns(back, 0.74f, 1f, 6);
            s_back = QAUi.Button(back, "‹ Back", QAUi.Surface2, Back, 32);

            var status = QAUi.Child(tab, "Status"); QAUi.TopBand(status, 96, 110, 6, 6);
            s_status = QAUi.Label(status, "", 28, TextAnchor.UpperLeft, QAUi.Text2);

            var list = QAUi.Child(tab, "List"); QAUi.Stretch(list, 0, 0, 212, 150);
            s_list = QAUi.Scroll(list, 12);

            var buttons = QAUi.Child(tab, "Buttons"); QAUi.BottomBand(buttons, 0, 136);
            var save = QAUi.Child(buttons, "Save"); QAUi.Columns(save, 0f, 0.22f, 10);
            s_save = QAUi.Button(save, "Save", QAUi.Go, Save, 36);
            var discard = QAUi.Child(buttons, "Discard"); QAUi.Columns(discard, 0.22f, 0.47f, 10);
            s_discard = QAUi.Button(discard, "Undo my changes", QAUi.Surface2, Discard, 28);
            var check = QAUi.Child(buttons, "Check"); QAUi.Columns(check, 0.47f, 0.72f, 10);
            s_check = QAUi.Button(check, "Check for mistakes", QAUi.Primary, CheckAll, 28);
            var reset = QAUi.Child(buttons, "Reset"); QAUi.Columns(reset, 0.72f, 1f, 10);
            s_reset = QAUi.Button(reset, "Use the build's version", QAUi.StopRed, Reset, 26);

            Show();
            return tab.gameObject;
        }

        /// Called when the screen is shown: the file may have changed (console, sync, reset).
        public static void OnShow() { if (s_list != null) Show(); }

        static SpecEdit Edit => s_spec == null ? null : SpecEdit.Open(s_spec);

        // ------------------------------------------------------------------ views

        static void Show()
        {
            QAUi.Clear(s_list);
            if (s_spec == null) ShowPicker();
            else if (s_catalog) ShowCatalog();
            else
            {
                var t = Edit.Resolve(s_path);
                if (t.Error != null) { s_message = "That item is gone."; s_path = Parent(s_path); t = Edit.Resolve(s_path); }
                if (s_path.Length == 0) ShowItem(Edit.Schema, Edit.Doc, "");
                else if (t.Item == null && !t.IsField) ShowList(t);
                else ShowItem(t.Node, t.Item, s_path);
            }
            UpdateStatus();
            QAUi.Rebuild(s_list);
        }

        static void ShowPicker()
        {
            QAUi.Row(s_list, $"<color={QAUi.T2}>What do you want to change? Your changes stay on this phone until you Save; the PC picks them up with Sync in the QA Tool.</color>", 30, QAUi.Ground);
            foreach (var name in SpecSchema.Names)
            {
                var n = name;
                var open = SpecEdit.Open(n);
                QAUi.Row(s_list, $"<b>{QAWords.SpecTitle(n)}</b>\n<size=30><color={QAUi.T2}>{Describe(n)}</color></size>\n<size=28><color={(SpecStore.BaseState(n) == SpecBase.Baked || SpecStore.BaseState(n) == SpecBase.Current ? QAUi.T3 : QAUi.Yellow)}>{QAUi.Plain(QAWords.Origin(n))}</color>{(open.Dirty ? $"  <color={QAUi.Yellow}>· unsaved changes</color>" : "")}{(n == "tracking_plan" && open.ToCheckCount() > 0 ? $"\n<color={QAUi.Yellow}>{QAWords.Plural(open.ToCheckCount(), "value")} from the game code still to check</color>" : "")}</size>",
                    38, QAUi.Surface, () => { s_spec = n; s_path = ""; s_pending.Clear(); s_choice.Clear(); s_message = null; Show(); }).lineSpacing = 1.1f;
            }
            QAUi.Row(s_list, $"<size=28><color={QAUi.T3}>Levels (what the game must ship) are changed on the PC: the sheet's Level_range tab, then Sync; no new build. To play only some levels in a run, use Test settings.</color></size>", 28, QAUi.Ground);
        }

        static string Describe(string n)
        {
            var d = SpecEdit.Open(n).Doc;
            var schema = SpecSchema.For(n);
            // an object of whole numbers (Test settings) says how many are set; other objects their name (step 4b-a)
            string Obj(SpecNode c) => !(d[c.Key] is JObject o) ? null
                : c.Fields.Count > 0 && c.Fields.All(f => f.Kind == SpecFieldKind.Int || f.Kind == SpecFieldKind.OptInt)
                    ? $"{c.Fields.Count(f => o[f.Key] != null && o[f.Key].Type != JTokenType.Null)} of {c.Fields.Count} values set" : c.Label.ToLowerInvariant();
            return string.Join(" · ", schema.Children.Select(c => c.Kind == SpecNodeKind.Object ? Obj(c) :
                QAWords.CountOf(d[c.Key] is JContainer cc ? (cc is JArray a ? a.Count : ((JObject)cc).Count) : 0, c.Label)).Where(s => s != null));
        }

        static void ShowList(SpecTarget t)
        {
            var node = t.Node;
            if (node.Key == "events" && s_spec == "tracking_plan")
            {
                var check = Edit.ToCheckCount();
                QAUi.Row(s_list, $"<color=#8DB8FF><b>+ Add an event from the game code</b></color>\n<size=28><color={QAUi.T2}>Pick from the events the game really sends. Events you don't pick are Not tested: the Live Check stays quiet about them.</color></size>" +
                    (check > 0 ? $"\n<size=28><color={QAUi.Yellow}>{QAWords.Plural(check, "value")} from the game code still to check</color></size>" : ""), 34, QAUi.InfoBg, () => { s_catalog = true; s_message = null; Show(); }).lineSpacing = 1.1f;
            }
            if (t.Container is JArray arr)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    if (!(arr[i] is JObject item)) continue;
                    var key = node.KeyField != null ? (string)item[node.KeyField] : null;
                    var path = $"{s_path}[{(key ?? "#" + i)}]";
                    QAUi.Row(s_list, Summary(node, item, i), 34, QAUi.Surface, () => Go(path)).lineSpacing = 1.1f;
                }
            }
            else if (t.Container is JObject map)
            {
                foreach (var p in map.Properties().ToList())
                {
                    var path = $"{s_path}[{p.Name}]";
                    var text = node.ValueField != null ? $"<b>{QAUi.Plain(p.Name)}</b>\n<size=30><color={QAUi.T2}>{QAUi.Plain(RuleKinds.Short(SpecSchema.ToText(node.ValueField, p.Value)))}</color></size>" : Summary(node, p.Value as JObject, -1, p.Name);
                    QAUi.Row(s_list, text, 34, QAUi.Surface, () => Go(path)).lineSpacing = 1.1f;
                }
            }
            var single = node.Label.EndsWith("ies") ? node.Label.Substring(0, node.Label.Length - 3) + "y" : node.Label.TrimEnd('s');
            QAUi.Row(s_list, $"<color={QAUi.Green}>+ Add {single.ToLowerInvariant()}</color>", 34, QAUi.Surface, () =>
            {
                try { var np = Edit.Add(s_path); s_message = "Added. Fill it in, then Save."; QALog.Info(Module, $"{s_spec}: added {np}"); Go(np); }
                catch (ArgumentException e) { s_message = e.Message; Show(); }
            });
        }

        /// A list row in plain words, e.g. "context" / "must be sent · One of -1, 0, 1 · 2 special cases".
        static string Summary(SpecNode node, JObject item, int index, string mapKey = null)
        {
            if (item == null) return QAUi.Plain(mapKey ?? "");
            var key = mapKey ?? (node.KeyField != null ? (string)item[node.KeyField] : null);
            if (node.Key == "conditions")
                return $"When <b>{QAUi.Plain((string)SpecEdit.Value(item, "when.param"))}</b> is <b>{QAUi.Plain((string)SpecEdit.Value(item, "when.equals"))}</b> → {QAUi.Plain(RuleKinds.Short((string)item["then"]))}";
            if (node.Key == "expects")
                return $"<b>{QAUi.Plain((string)item["event"])}{(string.IsNullOrEmpty((string)item["param"]) ? "" : " · " + QAUi.Plain((string)item["param"]))}</b>\n<size=30><color={QAUi.T2}>{QAUi.Plain(RuleKinds.Short((string)item["rule"]))}</color></size>";
            if (node.Key == "steps")
                return $"<b>{QAUi.Plain((string)item["step"])}. {QAUi.Plain(QAWords.Step((string)item["action"]))}</b>{(item["expects"] is JArray ex && ex.Count > 0 ? $"\n<size=30><color={QAUi.T2}>{QAWords.Plural(ex.Count, "expected event")}</color></size>" : "")}";
            var title = node.Key == "scenarios" && !string.IsNullOrEmpty((string)item["title"]) ? (string)item["title"] : node.Key == "unlocks" ? QAWords.Feature(key) : key;
            var parts = new List<string>();
            foreach (var f in node.Fields)
            {
                if (f.Key == node.KeyField || f.Key == "description" || f.Key == "source" || f.Key == "note" || f.Key == "title" || f.Key == "path") continue;
                var v = SpecSchema.ToText(f, SpecEdit.Value(item, f.Key));
                if (v.Length == 0) continue;
                if (f.Kind == SpecFieldKind.Bool) parts.Add(v == "true" ? f.Label.ToLowerInvariant() : (f.Key == "required" ? "optional" : "not " + f.Label.ToLowerInvariant()));
                else if (f.Kind == SpecFieldKind.Rule) parts.Add(RuleKinds.Short(v));
                else if (f.Kind == SpecFieldKind.Choice) parts.Add((f.Key == "type" ? "" : f.Label.ToLowerInvariant() + " ") + ChoiceName(f, v).ToLowerInvariant());
                else if (f.Kind == SpecFieldKind.Int || f.Kind == SpecFieldKind.OptInt) parts.Add(f.Label.ToLowerInvariant().Split('(')[0].Trim() + " " + v);
                else if (f.Key == "fixture") parts.Add("start: " + QAWords.StartState(v));
                else parts.Add(v);
                if (parts.Count >= 4) break;
            }
            foreach (var c in node.Children) if (item[c.Key] is JContainer cc && Count(cc) > 0) parts.Add(QAWords.CountOf(Count(cc), c.Label));
            // WP-PICK: Not tested, and the values from the game code still to check
            var mark = "";
            if (node.Key == "events" && SpecEdit.NotTested(item)) mark = $"\n<size=28><color={QAUi.T3}>Not tested: the Live Check stays quiet about it</color></size>";
            else if (node.Key == "events")
            {
                var n = item["params"] is JArray ps && ps.Count > 0 ? ps.OfType<JObject>().Count(SpecEdit.Marked) : SpecEdit.Marked(item) ? 1 : 0;
                if (n > 0) mark = $"\n<size=28><color={QAUi.Yellow}>From the game code: {QAWords.Plural(n, "value")} to check</color></size>";
            }
            else if (node.Key == "params" && SpecEdit.Marked(item)) mark = $"\n<size=28><color={QAUi.Yellow}>From the game code: check it</color></size>";
            return $"<b>{QAUi.Plain(title ?? (index >= 0 ? "item " + (index + 1) : ""))}</b>{(parts.Count > 0 ? $"\n<size=30><color={QAUi.T2}>{QAUi.Plain(string.Join(" · ", parts))}</color></size>" : "")}{mark}";
        }

        static int Count(JContainer c) => c is JArray a ? a.Count : ((JObject)c).Count;

        static void ShowItem(SpecNode node, JObject item, string path)
        {
            // a plain value in a map (a flag's rule): one field
            var t = path.Length == 0 ? null : Edit.Resolve(path);
            if (t != null && t.IsField) { FieldRow(t.Field, path, Edit.Get(path)); DeleteRow(path); return; }

            if (s_spec == "tracking_plan" && (node.Key == "events" || node.Key == "params")) PickRows(node, item, path);
            foreach (var f in node.Fields)
                FieldRow(f, Join(path, f.Key), Edit.Get(Join(path, f.Key)));
            foreach (var c in node.Children)
            {
                var cpath = Join(path, c.Key);
                var count = item[c.Key] is JContainer cc ? Count(cc) : 0;
                QAUi.Row(s_list, $"<b>{c.Label}</b>  ({count})  ›", 36, QAUi.InfoBg, () => Go(cpath));
            }
            if (path.Length > 0 && node.Kind != SpecNodeKind.Object) DeleteRow(path);
            if (path.Length > 0)
            {
                var extra = item.Properties().Where(p => node.Field(p.Name) == null && node.Child(p.Name) == null && p.Name != "when").Select(p => p.Name + ": " + Short(p.Value)).ToList();
                var rules = node.Fields.Where(f => f.Kind == SpecFieldKind.Rule).Select(f => $"{f.Key}: {Edit.Get(Join(path, f.Key))}").ToList();
                if (extra.Count + rules.Count > 0)
                {
                    QAUi.Row(s_list, $"<b>Technical details</b>  <color={QAUi.T3}>(for developers · tap to {(s_technical ? "close" : "open")})</color>" +
                        (s_technical ? $"\n<size=24><color={QAUi.T3}>{QAUi.Plain(string.Join(" · ", rules.Concat(extra)))}</color></size>" : ""), 30, QAUi.Ground, () => { s_technical = !s_technical; Show(); });
                }
            }
        }

        // ------------------------------------------------------------------ WP-PICK: events from the game code (D-063, D-064)

        /// An event: Tested Yes / No. A value from the game code: what it is, and Looks right.
        static void PickRows(SpecNode node, JObject item, string path)
        {
            if (node.Key == "events")
            {
                var name = (string)item["name"];
                var row = FieldBox(new SpecField("tested", SpecFieldKind.Bool, "Tested"));
                var tested = !SpecEdit.NotTested(item);
                ChoiceGrid(row, new[] { "Yes", "No" }, tested ? 0 : 1, i =>
                {
                    Edit.SetTested(name, i == 0);
                    s_message = i == 0 ? "Tested again, with the expected results it had. Save to keep it." : "Not tested: nothing is deleted, and the Live Check stays quiet about it. Save to keep it.";
                    QALog.Info(Module, $"{s_spec}: {name} tested = {(i == 0 ? "yes" : "no")}");
                    Show();
                });
                SmallText(row, "Help", tested ? "No = the Live Check stays quiet about this event; its expected results are kept for later." : "Its expected results are kept. Tap Yes to test it again.", QAUi.Text3);
                var marked = item["params"] is JArray ps ? ps.OfType<JObject>().Where(SpecEdit.Marked).Select(p => (string)p["name"]).ToList() : new List<string>();
                if (marked.Count > 0)
                    QAUi.Row(s_list, $"<color={QAUi.Yellow}><b>{QAWords.Plural(marked.Count, "value")} from the game code to check</b></color>\n<size=28><color={QAUi.T2}>{QAUi.Plain(string.Join(", ", marked))}: open each one, or tap here if they all look right.</color></size>", 30, QAUi.Surface, () =>
                    {
                        if (!Confirm("all " + path)) { s_message = "Tap again within 3 seconds: every value of this event is marked as checked by you."; UpdateStatus(); return; }
                        foreach (var m in marked) Edit.Confirm($"{path}.params[{m}]");
                        s_message = "Marked as checked. Save to keep it."; QALog.Info(Module, $"{s_spec}: {path} all values confirmed");
                        Show();
                    }).lineSpacing = 1.1f;
            }
            if (!SpecEdit.Marked(item)) return;
            var source = (string)item["source"];
            QAUi.Row(s_list, $"<color={QAUi.Yellow}><b>From the game code: check it</b></color>\n<size=28><color={QAUi.T2}>Copied from the game code ({QAUi.Plain(source ?? "")}). A bug in the game would pass until you check it. Change it, or tap Looks right.</color></size>", 30, QAUi.Surface).lineSpacing = 1.1f;
            QAUi.Row(s_list, $"<color={QAUi.Green}><b>Looks right</b></color>", 34, QAUi.Surface, () =>
            {
                Edit.Confirm(path);
                s_message = "Marked as checked by you. Save to keep it."; QALog.Info(Module, $"{s_spec}: {path} confirmed");
                Show();
            });
        }

        /// "Events in the game code": the build's event catalog; tap one to test it.
        static void ShowCatalog()
        {
            var c = QASpecs.Catalog;
            if (c == null)
            {
                QAUi.Row(s_list, $"<color={QAUi.T2}>This build has no list of the game code's events. On the PC: Run code checks, then Make a test build.</color>", 30, QAUi.Ground);
                return;
            }
            var events = (Edit.Doc["events"] as JArray)?.OfType<JObject>().ToList() ?? new List<JObject>();
            QAUi.Row(s_list, $"<color={QAUi.T2}>{QAWords.Plural(c.events.Count, "event")} in the game code. Tap one to test it: it comes with its parameters and the values the code makes obvious, marked <color={QAUi.Yellow}>From the game code: check it</color>. Events you don't pick are Not tested.</color>", 28, QAUi.Ground).lineSpacing = 1.1f;
            foreach (var ce in c.events)
            {
                var e = ce;
                var inPlan = events.FirstOrDefault(x => (string)x["name"] == e.name);
                var state = inPlan == null ? $"<color={QAUi.T3}>Not tested</color>" : SpecEdit.NotTested(inPlan) ? $"<color={QAUi.T3}>Not tested (unticked)</color>" : $"<color={QAUi.Green}>Tested</color>";
                var sends = e.@params.Count == 0 ? "no parameters" : string.Join(", ", e.@params.Take(5).Select(p => p.name + (p.values.Count == 1 ? " = " + p.values[0] : p.values.Count > 1 ? " (" + string.Join(" or ", p.values.Take(3)) + ")" : ""))) + (e.@params.Count > 5 ? $", +{e.@params.Count - 5} more" : "");
                var badges = new List<string>();
                if (e.status == "unused") badges.Add("Never sent: unused code");
                else if (e.status == "no-caller") badges.Add("Never sent: nothing in the game calls it");
                if (e.destination == "adjust") badges.Add("Adjust only");
                if (e.pattern) badges.Add("Name built at runtime");
                QAUi.Row(s_list, $"<b>{QAUi.Plain(e.name)}</b>  {state}\n<size=28><color={QAUi.T2}>Sends {QAUi.Plain(sends)}</color></size>" +
                    (badges.Count > 0 ? $"\n<size=28><color={(e.NeverSent ? QAUi.Yellow : QAUi.T3)}>{QAUi.Plain(string.Join(" · ", badges))}</color></size>" : ""), 32, QAUi.Surface, () => Pick(e)).lineSpacing = 1.1f;
            }
            QAUi.Row(s_list, $"<size=26><color={QAUi.T3}>The list comes with the test build (from the PC's code checks, game commit {QAUi.Plain(c.gameCommit ?? "?")}).</color></size>", 26, QAUi.Ground);
        }

        static void Pick(CatalogEvent e)
        {
            var before = (Edit.Doc["events"] as JArray)?.OfType<JObject>().FirstOrDefault(x => (string)x["name"] == e.name);
            var wasTested = before != null && !SpecEdit.NotTested(before);
            var path = Edit.AddFromCatalog(e);
            QALog.Info(Module, $"{s_spec}: {e.name} picked from the game code ({(before == null ? "added, values marked check by hand" : wasTested ? "already tested" : "tested again")})");
            s_catalog = false; s_path = path;
            s_message = (before == null ? "Added from the game code. Check the values marked in yellow, then Save." : wasTested ? "Already tested." : "Tested again, with the expected results it had. Save to keep it.") +
                        (e.NeverSent ? " Note: the game never sends this event, so a Live Check will list it as Not checked this time." : e.destination == "adjust" ? " It goes to Adjust only." : "");
            Show();
        }

        static string Short(JToken v) { var s = v.Type == JTokenType.String ? (string)v : v.ToString(Newtonsoft.Json.Formatting.None); s = s.Replace("\n", " "); return s.Length > 60 ? s.Substring(0, 60) + "…" : s; }

        static void DeleteRow(string path)
        {
            QAUi.Row(s_list, $"<color={QAUi.Red}>Delete this (tap twice)</color>", 32, QAUi.Surface, () =>
            {
                if (!Confirm("delete " + path)) { s_message = "Tap Delete again within 3 seconds to delete it."; UpdateStatus(); return; }
                try { Edit.Remove(path); s_message = "Deleted. Save to keep it that way."; QALog.Info(Module, $"{s_spec}: deleted {path}"); s_pending.Keys.Where(k => k.StartsWith(path)).ToList().ForEach(k => s_pending.Remove(k)); Go(Parent(path)); }
                catch (ArgumentException e) { s_message = e.Message; Show(); }
            });
        }

        // ------------------------------------------------------------------ fields

        static RectTransform FieldBox(SpecField f)
        {
            var row = QAUi.Child(s_list, "Field_" + f.Key);
            var v = row.gameObject.AddComponent<VerticalLayoutGroup>();
            v.childControlWidth = true; v.childControlHeight = true; v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            v.padding = new RectOffset(26, 26, 18, 20); v.spacing = 10;
            QAUi.Panel(row, QAUi.Surface, false);
            var label = QAUi.Child(row, "Label"); var lt = QAUi.Label(label, $"{f.Label}{(f.Required ? $" <color={QAUi.T3}>(needed)</color>" : "")}", 30, TextAnchor.UpperLeft, QAUi.Text3);
            lt.verticalOverflow = VerticalWrapMode.Overflow;
            return row;
        }

        static Text SmallText(RectTransform parent, string name, string text, Color color)
        {
            var rt = QAUi.Child(parent, name);
            var t = QAUi.Label(rt, text, 28, TextAnchor.UpperLeft, color);
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        static void FieldRow(SpecField f, string path, string value)
        {
            if (f.Kind == SpecFieldKind.Rule) { RuleRow(f, path, value); return; }
            var row = FieldBox(f);
            if (f.Kind == SpecFieldKind.Bool || f.Kind == SpecFieldKind.Choice)
            {
                var codes = f.Kind == SpecFieldKind.Bool ? new[] { "true", "false" } : f.Choices;
                ChoiceGrid(row, codes.Select(c => f.Kind == SpecFieldKind.Bool ? (c == "true" ? "Yes" : "No") : ChoiceName(f, c)).ToArray(), Array.IndexOf(codes, value), i =>
                {
                    var err = Edit.Set(path, codes[i]);
                    if (err == null) QALog.Info(Module, $"{s_spec}: {path} = {codes[i]}");
                    s_message = err; Show();
                });
                if (!string.IsNullOrEmpty(f.Help)) SmallText(row, "Help", QAUi.Plain(f.Help), QAUi.Text3);
                return;
            }
            var input = Input(row, value);
            var error = SmallText(row, "Error", "", QAUi.Hex(QAUi.Red));
            error.gameObject.SetActive(false);
            if (s_pending.TryGetValue(path, out var bad)) { input.text = bad; ShowError(error, Edit.Check(path, bad)); }
            input.onValueChanged.AddListener(text => ShowError(error, text == Edit.Get(path) ? null : Edit.Check(path, text)));
            input.onEndEdit.AddListener(text =>
            {
                if (text == Edit.Get(path)) { s_pending.Remove(path); ShowError(error, null); UpdateStatus(); return; }
                var err = Edit.Set(path, text);
                ShowError(error, err);
                if (err != null) { s_pending[path] = text; QALog.Info(Module, $"{s_spec}: {path} refused: {err}"); UpdateStatus(); return; }
                s_pending.Remove(path);
                QALog.Info(Module, $"{s_spec}: {path} = {Secrets(text)}");
                // renaming an item's key moves the current path with it
                var t = Edit.Resolve(Parent(path));
                if (Parent(path) == s_path && t.Error != null && t.Node?.KeyField == f.Key) { s_path = ReplaceKey(s_path, text); Show(); }
                else UpdateStatus();
            });
            if (f.Key == "action") SmallText(row, "Means", $"Means: {QAUi.Plain(QAWords.Step(value))}", QAUi.Text2);
            if (f.Key == "fixture" && !string.IsNullOrEmpty(value)) SmallText(row, "Means", $"Means: {QAUi.Plain(QAWords.StartState(value))}", QAUi.Text2);
            if (!string.IsNullOrEmpty(f.Help)) SmallText(row, "Help", QAUi.Plain(f.Help), QAUi.Text3);
        }

        /// The expected value: pick a kind, then type its values; the sentence it means is shown under it.
        static void RuleRow(SpecField f, string path, string value)
        {
            var row = FieldBox(f);
            if (!s_choice.TryGetValue(path, out var choice)) choice = RuleKinds.Parse(s_pending.TryGetValue(path, out var p) ? p : value);
            var more = s_moreKinds.Contains(path) || RuleKinds.More.Contains(choice.Kind);
            var kinds = RuleKinds.Common.Concat(more ? RuleKinds.More : new RuleKind[0]).ToList();
            var labels = kinds.Select(RuleKinds.Label).ToList();
            if (!more) labels.Add("More kinds…");
            ChoiceGrid(row, labels.ToArray(), kinds.IndexOf(choice.Kind), i =>
            {
                if (i >= kinds.Count) { s_moreKinds.Add(path); Show(); return; }
                var keep = choice.Kind == kinds[i] ? choice : new RuleChoice(kinds[i], kinds[i] == RuleKind.Raw ? RuleKinds.Compose(choice) : "");
                Apply(path, keep);
                Show();
            });

            var boxes = RuleKinds.Boxes(choice.Kind);
            var sentence = SmallText(row, "Sentence", "", QAUi.Hex(QAUi.Green));
            var error = SmallText(row, "Error", "", QAUi.Hex(QAUi.Red));
            void Update()
            {
                var rule = RuleKinds.Compose(choice);
                var err = Edit.Check(path, rule);
                sentence.text = err == null ? RuleKinds.Sentence(rule) : "";
                error.text = err == null ? "" : "Not complete yet: " + err;
                sentence.gameObject.SetActive(err == null); error.gameObject.SetActive(err != null);
                QAUi.Rebuild(s_list);
            }
            for (int b = 0; b < boxes.Length; b++)
            {
                var n = b;
                SmallText(row, "BoxLabel" + b, boxes[b], QAUi.Text3);
                var input = Input(row, n == 0 ? choice.A : n == 1 ? choice.B : choice.C);
                input.onEndEdit.AddListener(text =>
                {
                    if (n == 0) choice.A = text; else if (n == 1) choice.B = text; else choice.C = text;
                    Apply(path, choice);
                    Update();
                    UpdateStatus();
                });
            }
            sentence.transform.SetAsLastSibling(); error.transform.SetAsLastSibling();
            Update();
        }

        /// Writes the picker's rule when it is complete; an incomplete one is held (red, can't be saved).
        static void Apply(string path, RuleChoice choice)
        {
            s_choice[path] = choice;
            var rule = RuleKinds.Compose(choice);
            if (rule == Edit.Get(path)) { s_pending.Remove(path); return; }
            var err = Edit.Set(path, rule);
            if (err == null) { s_pending.Remove(path); QALog.Info(Module, $"{s_spec}: {path} = {Secrets(rule)} ({choice.Kind})"); }
            else s_pending[path] = rule;
        }

        /// Choice buttons in rows of up to 3 (blue = selected).
        static void ChoiceGrid(RectTransform parent, string[] labels, int selected, Action<int> onPick)
        {
            var grid = QAUi.Child(parent, "Choices");
            var g = grid.gameObject.AddComponent<GridLayoutGroup>();
            g.cellSize = new Vector2(300, 92); g.spacing = new Vector2(12, 12);
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount; g.constraintCount = 3;
            var rows = (labels.Length + 2) / 3;
            grid.gameObject.AddComponent<LayoutElement>().minHeight = rows * 92 + (rows - 1) * 12;
            for (int i = 0; i < labels.Length; i++)
            {
                var c = QAUi.Child(grid, "Choice_" + i);
                var n = i;
                QAUi.Button(c, labels[i], i == selected ? QAUi.Primary : QAUi.Surface2, () => onPick(n), 28);
            }
        }

        /// A choice's code in words (Text, Whole number, Locked, Non-consumable, Yes …).
        static string ChoiceName(SpecField f, string code)
        {
            if (f.Key == "type" && f.Choices == SpecSchema.Types)
                switch (code) { case "": return "Any"; case "string": return "Text"; case "long": return "Whole number"; case "double": return "Decimal number"; case "bool": return "Yes-No"; }
            switch (code)
            {
                case "": return "(none)";
                case "NonConsumable": return "Non-consumable";
                case "yes": return "Yes";
                case "no": return "No";
                default: return char.ToUpperInvariant(code[0]) + code.Substring(1);
            }
        }

        static string Secrets(string s) => s != null && s.Length > 80 ? s.Substring(0, 80) + "…" : s;

        static void ShowError(Text error, string err)
        {
            if (error == null) return;
            error.text = err ?? "";
            error.gameObject.SetActive(err != null);
            QAUi.Rebuild(s_list);
        }

        static InputField Input(RectTransform parent, string value)
        {
            var rt = QAUi.Child(parent, "Input");
            rt.gameObject.AddComponent<LayoutElement>().minHeight = 92;
            var img = QAUi.Panel(rt, QAUi.Field, true);
            var trt = QAUi.Child(rt, "Text"); QAUi.Stretch(trt, 20, 20, 6, 6);
            var text = QAUi.Label(trt, "", 34, TextAnchor.MiddleLeft);
            text.supportRichText = false; text.horizontalOverflow = HorizontalWrapMode.Overflow;
            var prt = QAUi.Child(rt, "Placeholder"); QAUi.Stretch(prt, 20, 20, 6, 6);
            var ph = QAUi.Label(prt, "(empty: tap to type)", 30, TextAnchor.MiddleLeft, QAUi.Text3);
            ph.fontStyle = FontStyle.Italic;
            var input = rt.gameObject.AddComponent<InputField>();
            input.targetGraphic = img; input.textComponent = text; input.placeholder = ph;
            input.lineType = InputField.LineType.SingleLine;
            input.text = value ?? "";
            return input;
        }

        // ------------------------------------------------------------------ navigation and buttons

        static void Go(string path) { s_catalog = false; s_path = path; Show(); s_message = null; }

        static void Back()
        {
            if (s_spec == null) return;
            if (s_catalog) { s_catalog = false; s_message = null; Show(); return; }
            if (s_path.Length == 0) { s_spec = null; s_pending.Clear(); s_choice.Clear(); }
            else s_path = Parent(s_path);
            s_message = null;
            Show();
        }

        /// "events[game_over].params[context]" → "events[game_over].params" → "events[game_over]" → "events" → "".
        static string Parent(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            if (path.EndsWith("]")) { int open = path.LastIndexOf('['); return path.Substring(0, open); }
            int dot = LastTopDot(path);
            return dot < 0 ? "" : path.Substring(0, dot);
        }

        static int LastTopDot(string path)
        {
            int depth = 0;
            for (int i = path.Length - 1; i >= 0; i--)
            {
                if (path[i] == ']') depth++; else if (path[i] == '[') depth--;
                else if (path[i] == '.' && depth == 0) return i;
            }
            return -1;
        }

        static string ReplaceKey(string itemPath, string newKey) { int open = itemPath.LastIndexOf('['); return itemPath.Substring(0, open) + "[" + newKey + "]"; }
        static string Join(string a, string b) => a.Length == 0 ? b : a + "." + b;

        /// "Tracking events › game_over › Parameters › context" from the path.
        static string Crumb()
        {
            var parts = new List<string> { QAWords.SpecTitle(s_spec) };
            if (s_catalog) return parts[0] + " › Events in the game code";
            if (s_path.Length == 0) return parts[0];
            var node = Edit.Schema;
            foreach (var (name, key) in SpecEdit.Parse(s_path))
            {
                var child = node?.Child(name);
                if (child != null) node = child;
                if (key == null) parts.Add(child?.Label ?? name);
                else parts.Add(key.StartsWith("#") ? "item " + (int.Parse(key.Substring(1)) + 1) : key);
            }
            return string.Join(" › ", parts);
        }

        static bool Confirm(string what)
        {
            if (s_confirmWhat == what && Time.realtimeSinceStartup < s_confirmUntil) { s_confirmWhat = null; return true; }
            s_confirmWhat = what; s_confirmUntil = Time.realtimeSinceStartup + 3f;
            return false;
        }

        static void Save()
        {
            if (s_spec == null) return;
            if (s_pending.Count > 0) { s_message = $"Not saved: {QAWords.Plural(s_pending.Count, "value")} in red still need fixing."; UpdateStatus(); return; }
            var rev = Edit.Save("owner on " + SystemInfo.deviceModel, out var err);
            s_message = err ?? $"Saved on this phone (v{rev})." + (QAValidator.Running ? " The running Live Check uses it now." : "") + " The PC picks it up with Sync.";
            QALog.Info(Module, $"{s_spec}: {s_message}");
            s_choice.Clear();
            Show();
        }

        static void Discard()
        {
            if (s_spec == null) return;
            Edit.Discard(); s_pending.Clear(); s_choice.Clear();
            s_message = "Your unsaved changes are undone.";
            QALog.Info(Module, $"{s_spec}: discarded, back to {SpecStore.Origin(s_spec)}");
            Show();
        }

        static void CheckAll()
        {
            if (s_spec == null) return;
            var problems = Edit.ValidateAll();
            s_message = problems.Count == 0 && s_pending.Count == 0 ? "No mistakes found: it can be saved." :
                $"{QAWords.Plural(problems.Count + s_pending.Count, "mistake")}: {string.Join(" | ", s_pending.Keys.Select(k => k + ": not complete").Concat(problems).Take(3))}";
            QALog.Info(Module, $"{s_spec} check: {s_message}");
            UpdateStatus();
        }

        static void Reset()
        {
            if (s_spec == null) return;
            if (!Confirm("reset " + s_spec)) { s_message = "Tap again within 3 seconds: your saved changes on this phone are set aside (kept in history) and the build's version is used."; UpdateStatus(); return; }
            SpecStore.ResetToBaked(s_spec);
            Edit.Reload(); s_pending.Clear(); s_choice.Clear(); s_path = "";
            s_message = "Now using the build's version.";
            QALog.Info(Module, $"{s_spec}: reset, now {SpecStore.Origin(s_spec)}");
            Show();
        }

        static void UpdateStatus()
        {
            if (s_status == null) return;
            s_back.interactable = s_spec != null;
            foreach (var b in new[] { s_save, s_discard, s_check, s_reset }) b.interactable = s_spec != null;
            if (s_spec == null) { s_crumb.text = "Pick what to change"; s_status.text = $"<color={QAUi.T3}>Nothing here is ever filled in from the live game: you decide what the game should do.</color>"; return; }
            var e = Edit;
            s_crumb.text = QAUi.Plain(Crumb());
            s_save.interactable = e.Dirty && s_pending.Count == 0;
            s_status.text = $"<color={QAUi.T3}>{QAUi.Plain(QAWords.Origin(s_spec))}</color>{(e.Dirty ? $"  <color={QAUi.Yellow}>· unsaved changes</color>" : "")}{(s_pending.Count > 0 ? $"  <color={QAUi.Red}>· {QAWords.Plural(s_pending.Count, "value")} to fix</color>" : "")}" +
                            (QAValidator.Running ? $"  <color={QAUi.T3}>· a Live Check is running</color>" : "") +
                            (s_message != null ? "\n" + QAUi.Plain(s_message) : "");
        }
    }
}
