#if QA_AUTOMATION
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace QA.Automation.UnitTests.Scanner
{
    /// WP-PICK (D-063, SIGNATURE_INDEX section 11): the Code Scanner's tracking sites as an event catalog, the list a QA
    /// picks the events to test from. Only what the code does: a pick copies `prefill` into tracking_plan with every
    /// value marked "from the code, check by hand", never as a confirmed expectation (D-037 stays for those).
    public static class EventCatalogBuilder
    {
        // Unity calls these itself: a method with one of these names has no caller in the code and still runs
        static readonly HashSet<string> s_unityMessages = new HashSet<string>
        {
            "Awake", "Start", "Update", "LateUpdate", "FixedUpdate", "Reset", "OnValidate", "OnGUI", "OnEnable", "OnDisable", "OnDestroy",
            "OnApplicationPause", "OnApplicationFocus", "OnApplicationQuit",
        };

        public static EventCatalog Build(SourceScan scan, IScanBindings b, string gameCommit) => Build(scan, b.UnusedCode, b.Game, gameCommit);

        /// unusedCode: project-relative files or folders the game never runs (KB section 15); the control passes none.
        public static EventCatalog Build(SourceScan scan, IReadOnlyList<string> unusedCode, string game, string gameCommit)
        {
            var facts = scan.Facts;
            var refs = new References(scan);
            var catalog = new EventCatalog { schema = "qa-event-catalog/1.0", game = game, gameCommit = gameCommit, tool = "Code Scanner" };
            var groups = new Dictionary<string, List<TrackingFact>>(); var order = new List<string>();
            foreach (var t in facts.tracking)
            {
                var name = t.@event ?? EventNames.FromFormat(t.pattern);
                if (name == null) { UnityEngine.Debug.Log($"[QA][scan] catalog: an event whose name is unknown at {t.where} ({t.eventFrom}): not listed"); continue; }
                if (!groups.TryGetValue(name, out var l)) { groups[name] = l = new List<TrackingFact>(); order.Add(name); }
                l.Add(t);
            }
            foreach (var name in order)
            {
                var sites = groups[name];
                var e = new CatalogEvent { name = name, pattern = EventNames.IsPattern(name) };
                bool Unused(TrackingFact t) => unusedCode.Any(u => File(t.where).StartsWith(u, StringComparison.Ordinal));
                if (sites.All(Unused))
                {
                    e.status = "unused";
                    e.why = $"never sent: unused template code ({string.Join(", ", sites.Select(s => Short(File(s.where))).Distinct())}, KB section 15)";
                }
                else
                {
                    var dead = sites.SelectMany(s => s.paths.Select(p => (s, p))).Where(x => !refs.Alive(x.p, x.s.method)).ToList();
                    var all = sites.Sum(s => Math.Max(1, s.paths.Count));
                    if (dead.Count == all && all > 0)
                    {
                        e.status = "no-caller";
                        e.why = "never sent: nothing in the game calls " + string.Join(", ", dead.Select(x => Outer(x.p, x.s.method)).Distinct());
                    }
                    else e.status = "sent";
                }
                var ua = sites.Count(s => s.sink.StartsWith("TrackUA", StringComparison.Ordinal));
                e.destination = sites.Any(s => s.allAgents) || (ua > 0 && ua < sites.Count) ? "both" : ua == sites.Count ? "adjust" : "firebase";
                foreach (var s in sites)
                    e.sites.Add(new CatalogSite { where = s.where, method = s.method, sink = s.sink, from = s.paths.Select(p => p.origins.FirstOrDefault() ?? s.method).Distinct().ToList() });
                Params(e, sites, gameCommit);
                e.prefill = Prefill(e, sites, gameCommit);
                catalog.events.Add(e);
            }
            int Rank(CatalogEvent x) => x.status == "sent" ? 0 : x.status == "no-caller" ? 1 : 2;
            catalog.events = catalog.events.OrderBy(Rank).ThenBy(x => x.name, StringComparer.Ordinal).ToList();
            return catalog;
        }

        static string File(string where) { var i = (where ?? "").LastIndexOf(':'); return i > 0 ? where.Substring(0, i) : where ?? ""; }
        static string Short(string where) { var i = (where ?? "").LastIndexOf('/'); return i >= 0 ? where.Substring(i + 1) : where; }
        static string Outer(PathFact p, string method) => p.originIds.FirstOrDefault() ?? (p.origins.FirstOrDefault() ?? method).Split(' ')[0];

        // ---------------------------------------------------------------- params and the values the code makes obvious

        sealed class ParamInfo
        {
            public string Name, Type, EntryWhere; public bool Always = true, AllKnown = true;
            public List<string> Values = new List<string>(); public HashSet<string> ValueWheres = new HashSet<string>();
        }

        static List<ParamInfo> Infos(List<TrackingFact> sites)
        {
            var infos = new List<ParamInfo>();
            foreach (var s in sites)
                foreach (var en in s.entries)
                    if (!infos.Any(i => i.Name == en.param)) infos.Add(new ParamInfo { Name = en.param, EntryWhere = en.where });
            foreach (var info in infos)
                foreach (var s in sites)
                {
                    if (!s.entries.Any(en => en.param == info.Name)) { info.Always = false; continue; }
                    if (s.paths.Count == 0) { info.AllKnown = false; continue; }
                    foreach (var p in s.paths)
                    {
                        if (!p.@params.TryGetValue(info.Name, out var pv)) { info.Always = false; continue; }
                        if (pv.sent != "yes") info.Always = false;
                        if (pv.sent == "no") continue;
                        if (info.Type == null && !string.IsNullOrEmpty(pv.type)) info.Type = pv.type.StartsWith("enum:", StringComparison.Ordinal) ? "string" : pv.type;
                        var known = pv.raw != null && pv.raw.Known && pv.value != Secrets.Masked && !Secrets.NameLooksSecret(info.Name);
                        if (!known) { info.AllKnown = false; continue; }
                        var v = CVal.Fmt(ExpectationCompare.Plain(pv.raw.Value));
                        if (!info.Values.Contains(v)) info.Values.Add(v);
                        if (pv.where != null) info.ValueWheres.Add(pv.where);
                    }
                }
            return infos;
        }

        static void Params(CatalogEvent e, List<TrackingFact> sites, string commit)
        {
            foreach (var i in Infos(sites))
                e.@params.Add(new CatalogParam
                {
                    name = i.Name, type = i.Type ?? "", sent = i.Always ? "always" : "sometimes", where = i.EntryWhere,
                    values = i.AllKnown ? i.Values.ToList() : new List<string>(),
                });
        }

        /// The tracking_plan event a pick adds (SIGNATURE_INDEX section 11, "prefill per param").
        static JObject Prefill(CatalogEvent e, List<TrackingFact> sites, string commit)
        {
            string Src(string where) => $"code@{commit} {Short(where)}";
            var o = new JObject { ["name"] = e.name, ["description"] = "" };
            var ps = new JArray();
            foreach (var i in Infos(sites))
            {
                string rule = "any";
                if (i.AllKnown && i.Values.Count == 1) rule = "=" + i.Values[0];
                else if (i.AllKnown && i.Values.Count > 1 && i.Values.All(v => v.Length > 0 && !v.Contains("|"))) rule = "in:" + string.Join("|", i.Values);
                if (RuleEvaluator.Check(rule) != null) rule = "any";
                var src = rule != "any" && i.ValueWheres.Count == 1 ? i.ValueWheres.First() : i.EntryWhere;
                ps.Add(new JObject
                {
                    ["name"] = i.Name, ["required"] = i.Always, ["type"] = i.Type ?? "", ["rule"] = rule, ["ruleOrigin"] = "code",
                    ["conditions"] = new JArray(), ["description"] = "", ["source"] = Src(src), ["checkByHand"] = true, ["row"] = "code",
                });
            }
            if (ps.Count == 0) { o["source"] = Src(sites[0].where); o["checkByHand"] = true; }
            o["row"] = "code";
            o["params"] = ps;
            return o;
        }

        public static string ToJson(EventCatalog c) =>
            JsonConvert.SerializeObject(c, Formatting.Indented, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }).Replace("\r\n", "\n") + "\n";

        // ---------------------------------------------------------------- does anything reach a method?

        /// Who could call a method: direct calls (the scanner's paths), any other mention of its name (+=, a delegate,
        /// nameof), a prefab button binding, a string with its name (Invoke, SendMessage), a constructor, a Unity message.
        sealed class References
        {
            readonly Dictionary<string, int> m_idents = new Dictionary<string, int>(StringComparer.Ordinal);
            readonly SourceScan m_scan; readonly HashSet<string> m_buttons, m_strings;

            public References(SourceScan scan)
            {
                m_scan = scan;
                foreach (var f in scan.Index.Files)
                    foreach (var t in f.Tokens)
                        if (t.Kind == CsTokenKind.Ident) m_idents[t.Text] = (m_idents.TryGetValue(t.Text, out var n) ? n : 0) + 1;
                m_buttons = new HashSet<string>(scan.Facts.buttons.Select(x => x.method).Where(x => x != null));
                m_strings = new HashSet<string>(scan.Strings.Select(x => x.value).Where(x => x != null));
            }

            /// False only when the path's outermost method is certainly never run by anything the scan can see.
            public bool Alive(PathFact p, string siteMethod)
            {
                if (p.callers.Count > 0) return true;                                   // the trace stopped, callers exist
                var id = p.originIds.FirstOrDefault() ?? siteMethod;
                var dot = id.LastIndexOf('.');
                if (dot <= 0) return true;                                              // a field initializer: runs with its type
                var type = id.Substring(0, dot); var name = id.Substring(dot + 1);
                var typeShort = type.Contains('.') ? type.Substring(type.LastIndexOf('.') + 1) : type;
                if (name == typeShort || s_unityMessages.Contains(name)) return true;
                if (m_buttons.Contains(name) || m_strings.Contains(name)) return true;
                // any call or mention by name counts: a call through an interface (AdEventsListener?.OnLogAdImpression)
                // or another receiver is not resolved to this method by the paths, so name-based is the safe side
                var decls = m_scan.Index.MethodsByName.TryGetValue(name, out var ms) ? ms.Count : 0;
                var mentions = m_idents.TryGetValue(name, out var n) ? n : 0;
                return mentions - decls > 0;
            }
        }
    }
}
#endif
