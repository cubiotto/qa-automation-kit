#if QA_AUTOMATION
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace QA.Automation.UnitTests.Scanner
{
    public enum ScanVerdict { Pass, Fail, NotFound }

    /// One expectation (one spec row) judged against the code facts. checkedAs says what the scan could see:
    /// value = a literal or constant compared by the rule; presence = the code sends it, the value is only known
    /// when the game runs (WP-U2 / Live Validator); exists = only that the thing is in the code.
    public sealed class ExpectationResult
    {
        public string id, spec, row, kind, what, expected, code, checkedAs, detail, known;
        public int revision;
        [JsonConverter(typeof(StringEnumConverter))] public ScanVerdict verdict;
        public List<string> where = new List<string>();
        [JsonIgnore] public string Verdict => verdict == ScanVerdict.Pass ? "PASS" : verdict == ScanVerdict.Fail ? "FAIL" : "NOT FOUND";
    }

    public sealed class ControlResult { public string name, planted, id, expected, actual; public bool matched; }
    public sealed class ScanCheck { public string name, detail; public bool ok; }
    public sealed class SpecUsed { public string name, source, sha; public int revision; }

    public sealed class ScanResult
    {
        public string schema = "qa-scan/1.0", game, commit, generatedUtc, unity, result, folder, roslynProbe;
        public Dictionary<string, int> counts = new Dictionary<string, int>();
        public List<SpecUsed> specs = new List<SpecUsed>();
        public List<string> seeds = new List<string>();
        public List<ExpectationResult> expectations = new List<ExpectationResult>();
        public List<ControlResult> controls = new List<ControlResult>();
        public List<ScanCheck> checks = new List<ScanCheck>();
        public List<string> unexpected = new List<string>();
        // WP-PICK: values pre-filled from the code no QA has checked yet; events unticked (no rows); the catalog's counts
        public List<string> toCheck = new List<string>(), notTested = new List<string>();
        public Dictionary<string, int> catalog = new Dictionary<string, int>();
        public Dictionary<string, int> gameMap;                                  // WP-AUTO step 2 (D-067): entries, unresolved, found, different, missed, extra, total, percent
    }

    public sealed class SpecSet
    {
        public TrackingPlanSpec Tracking; public UnlockFlowSpec Unlocks; public IapSpec Iap;
        public int TrackingRev, UnlocksRev, IapRev;
        public SpecSet Clone() => new SpecSet
        {
            Tracking = Copy(Tracking), Unlocks = Copy(Unlocks), Iap = Copy(Iap), TrackingRev = TrackingRev, UnlocksRev = UnlocksRev, IapRev = IapRev,
        };
        static T Copy<T>(T o) where T : class => o == null ? null : JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(o));
    }

    /// The compare step (SIGNATURE_INDEX section 9.1): every expectation against the code facts, before any build.
    /// It reads facts and specs only; a fresh fact never changes an expectation (RULES R16.2, D-037).
    public static class ExpectationCompare
    {
        public static List<ExpectationResult> Compare(SourceScan scan, SpecSet specs, IScanBindings b, List<string> unexpected = null)
        {
            var c = new Comparer(scan, specs, b);
            var r = new List<ExpectationResult>();
            if (specs.Tracking != null) { c.Events(r); c.Scenarios(r); }
            if (specs.Unlocks != null) c.Unlocks(r);
            if (specs.Iap != null) c.Iap(r);
            foreach (var e in r.Where(e => e.verdict != ScanVerdict.Pass))
                e.known = b.KnownIssue(e.id) ?? (e.id == "iap_spec:ads" ? specs.Iap?.adsWithRemoveAds?.knownIssue : null);
            unexpected?.AddRange(c.Unexpected());
            return r;
        }

        static bool RuntimeRule(string rule) => rule != null && (rule.Contains("state.") || rule.Contains("event(") || rule.Contains("elapsed("));

        static bool TypeMatches(string spec, string code)
        {
            if (string.IsNullOrEmpty(spec) || string.IsNullOrEmpty(code)) return true;
            if (code.StartsWith("enum:")) code = "string";                        // sent as its name
            if (spec == code) return true;
            return spec == "string" && code == "bool";                            // Firebase gets a bool as "True"/"False" text
        }

        internal static object Plain(object v) => v is EnumVal e ? e.Member : v;

        sealed class Comparer
        {
            readonly SourceScan m_scan; readonly SpecSet m_s; readonly IScanBindings m_b; readonly CodeFacts m_f;
            readonly Dictionary<string, List<TrackingFact>> m_sites;

            public Comparer(SourceScan scan, SpecSet s, IScanBindings b)
            {
                m_scan = scan; m_s = s; m_b = b; m_f = scan.Facts;
                // WP-PICK: a pattern site ("retained_user_day_{0}") is listed under its catalog name ("retained_user_day_{N}")
                m_sites = m_f.tracking.Where(t => t.@event != null || t.pattern != null).GroupBy(t => t.@event ?? EventNames.FromFormat(t.pattern)).ToDictionary(g => g.Key, g => g.ToList());
            }

            /// The call sites of a plan event: its own name, or (a plain name) the pattern sites it matches.
            bool Sites(string name, out List<TrackingFact> sites)
            {
                if (m_sites.TryGetValue(name, out sites)) return true;
                sites = m_sites.Where(kv => EventNames.IsPattern(kv.Key) && EventNames.Matches(kv.Key, name)).SelectMany(kv => kv.Value).ToList();
                return sites.Count > 0;
            }

            static string Short(string where)
            {
                if (where == null) return "?";
                var slash = where.LastIndexOf('/');
                return slash >= 0 ? where.Substring(slash + 1) : where;
            }

            static string PathName(PathFact p) => p.origins.Count > 0 ? p.origins[0].Split(' ')[0] : "?";

            ExpectationResult New(string id, string spec, int rev, string row, string kind, string what, string expected) =>
                new ExpectationResult { id = id, spec = spec, revision = rev, row = row, kind = kind, what = what, expected = expected };

            // ---------------------------------------------------------------- tracking events and params

            public void Events(List<ExpectationResult> r)
            {
                foreach (var e in m_s.Tracking.events.Where(e => !e.notTested))         // WP-PICK: unticked = not tested, no row
                {
                    var x = New("tracking_plan:event:" + e.name, "tracking_plan", m_s.TrackingRev, e.row, "event", e.name, "the game sends '" + e.name + "'");
                    if (Sites(e.name, out var sites))
                    {
                        x.verdict = ScanVerdict.Pass; x.checkedAs = "exists";
                        x.code = $"sent by {sites.Count} call site(s) in {string.Join(", ", sites.Select(s => s.method).Distinct())}";
                        x.where.AddRange(sites.Select(s => s.where));
                    }
                    else { x.verdict = ScanVerdict.NotFound; x.code = "no call site sends this event name"; }
                    r.Add(x);
                    foreach (var p in e.@params) r.Add(Param(e, p));
                }
            }

            ExpectationResult Param(EventSpec e, ParamSpec p)
            {
                var conds = p.conditions.Count == 0 ? "" : "; " + string.Join("; ", p.conditions.Select(c => c.ToString()));
                var x = New($"tracking_plan:param:{e.name}.{p.name}", "tracking_plan", m_s.TrackingRev, p.row, "param", e.name + "." + p.name,
                            $"{(p.required ? "required" : "optional")}{(string.IsNullOrEmpty(p.type) ? "" : ", " + p.type)}{(string.IsNullOrEmpty(p.rule) ? "" : ", " + p.rule)}{conds}");
                if (!Sites(e.name, out var sites)) { x.verdict = ScanVerdict.NotFound; x.code = "the event is not sent"; return x; }
                var entries = sites.SelectMany(s => s.entries.Where(en => en.param == p.name).Select(en => (s, en))).ToList();
                if (entries.Count == 0)
                {
                    x.verdict = p.required ? ScanVerdict.Fail : ScanVerdict.NotFound;
                    x.code = "the code never sends '" + p.name + "' with " + e.name;
                    x.where.AddRange(sites.Select(s => s.where));
                    return x;
                }
                x.where.AddRange(entries.Select(en => en.en.where).Distinct());
                var failures = new List<string>(); int valueChecks = 0;
                var sent = new List<string>(); var notSent = new List<string>();
                foreach (var site in sites)
                {
                    bool siteHasIt = site.entries.Any(en => en.param == p.name);
                    if (!siteHasIt) { if (p.required) failures.Add($"the call at {Short(site.where)} never sends it"); continue; }
                    var guard = site.entries.First(en => en.param == p.name).guard;
                    foreach (var pf in site.paths)
                    {
                        if (!pf.@params.TryGetValue(p.name, out var pv)) continue;
                        var pn = PathName(pf);
                        if (pv.sent != "yes")
                        {
                            notSent.Add($"{pn} ({pv.value}{(guard != null ? ", dropped by " + guard : "")})");
                            if (p.required) failures.Add($"not sent on the path {pn}: {guard ?? "a condition"} is {(pv.sent == "no" ? "false" : "unknown")} there (value {pv.value}, {Short(pv.where)})");
                        }
                        if (pv.sent == "no") { CheckConditions(p, pf, pv, pn, failures, ref valueChecks); continue; }
                        if (pv.raw != null && pv.raw.Known) sent.Add($"{pv.value} ({Short(pv.where)})");
                        if (!TypeMatches(p.type, pv.type)) failures.Add($"type {pv.type} but the spec says {p.type} ({Short(pv.where)}, path {pn})");
                        else if (!string.IsNullOrEmpty(p.type) && !string.IsNullOrEmpty(pv.type)) valueChecks++;
                        if (pv.sent == "yes" && pv.raw != null && pv.raw.Known && !string.IsNullOrEmpty(p.rule) && !RuntimeRule(p.rule))
                        {
                            var rr = RuleEvaluator.Evaluate(p.rule, true, Plain(pv.raw.Value), null);
                            if (rr.Verdict == RuleVerdict.Fail) failures.Add($"value {pv.value} ({Short(pv.where)}, path {pn}) breaks {p.rule}: expected {rr.Expected}");
                            if (rr.Verdict != RuleVerdict.Skip) valueChecks++;
                        }
                        CheckConditions(p, pf, pv, pn, failures, ref valueChecks);
                    }
                }
                x.code = (sent.Count > 0 ? "sent: " + string.Join(", ", sent.Distinct()) : "sent with a value known only at runtime")
                         + (notSent.Count > 0 ? "; not sent on: " + string.Join(", ", notSent.Distinct()) : "");
                x.verdict = failures.Count > 0 ? ScanVerdict.Fail : ScanVerdict.Pass;
                x.checkedAs = valueChecks > 0 ? "value" : "presence";
                x.detail = failures.Count > 0 ? string.Join(" | ", failures.Distinct()) : null;
                return x;
            }

            void CheckConditions(ParamSpec p, PathFact pf, ParamValueFact pv, string pn, List<string> failures, ref int valueChecks)
            {
                foreach (var c in p.conditions)
                {
                    if (c.when == null || !pf.@params.TryGetValue(c.when.param, out var other)) continue;
                    if (other.sent != "yes" || other.raw == null || !other.raw.Known) continue;
                    if (!RuleEvaluator.SameValue(CVal.Fmt(Plain(other.raw.Value)), c.when.equals)) continue;
                    if (pv.sent == "maybe" || RuntimeRule(c.then)) continue;
                    bool present = pv.sent == "yes";
                    if (present && (pv.raw == null || !pv.raw.Known) && c.then != "absent") continue;
                    var rr = RuleEvaluator.Evaluate(c.then, present, present ? Plain(pv.raw?.Value) : null, null);
                    valueChecks++;
                    if (rr.Verdict == RuleVerdict.Fail)
                        failures.Add($"when {c.when.param} = {c.when.equals} (path {pn}) the spec expects {c.then}, the code {(present ? "sends " + pv.value : "doesn't send it")}");
                }
            }

            // ---------------------------------------------------------------- scenarios

            public void Scenarios(List<ExpectationResult> r)
            {
                foreach (var s in m_s.Tracking.scenarios)
                    foreach (var st in s.steps)
                        foreach (var ex in st.expects)
                            r.Add(Scenario(s, st, ex));
            }

            ExpectationResult Scenario(ScenarioSpec s, ScenarioStep st, ScenarioExpect ex)
            {
                var name = string.IsNullOrEmpty(ex.param) ? ex.@event : ex.@event + "." + ex.param;
                var x = New($"tracking_plan:scenario:{s.id}/{st.step}/{ex.@event}.{ex.param}", "tracking_plan", m_s.TrackingRev, ex.row, "scenario",
                            $"{s.id} step {st.step} ({st.action}): {name}", string.IsNullOrEmpty(ex.rule) ? "(no rule)" : ex.rule);
                if (!Sites(ex.@event, out var sites)) { x.verdict = ScanVerdict.NotFound; x.code = "the event is not sent"; return x; }
                var origins = m_b.ActionOrigins(st.action);
                var all = sites.SelectMany(site => site.paths.Select(pf => (site, pf))).ToList();
                var matched = origins == null ? all : all.Where(t => t.pf.originIds.Concat(t.pf.callers.Select(cl => cl.Split(' ')[0])).Any(origins.Contains)).ToList();
                x.where.AddRange(sites.Select(site => site.where));
                if (string.IsNullOrEmpty(ex.param))
                {
                    x.verdict = ScanVerdict.Pass; x.checkedAs = "exists";
                    x.code = $"'{ex.@event}' is in the code";
                    x.detail = "whether it stays " + (ex.rule ?? "") + " in this step is behaviour: the Live Validator judges it";
                    return x;
                }
                if (origins != null && matched.Count == 0)
                {
                    x.verdict = ScanVerdict.NotFound;
                    x.code = $"no path from {string.Join(" / ", origins)} sends {ex.@event}";
                    return x;
                }
                var scope = origins == null ? "all paths (no action binding for '" + st.action + "')" : "paths from " + string.Join(" / ", origins.Where(o => matched.Any(t => t.pf.originIds.Contains(o) || t.pf.callers.Any(cl => cl.StartsWith(o + " ")))));
                bool anyEntry = sites.Any(site => site.entries.Any(en => en.param == ex.param));
                if (!anyEntry)
                {
                    x.verdict = ex.rule == "absent" ? ScanVerdict.Pass : ScanVerdict.Fail; x.checkedAs = "value";
                    x.code = "the code never sends '" + ex.param + "'";
                    return x;
                }
                var failures = new List<string>(); var seen = new List<string>(); int valueChecks = 0;
                foreach (var (site, pf) in matched)
                {
                    var pn = PathName(pf);
                    pf.@params.TryGetValue(ex.param, out var pv);
                    var guard = site.entries.FirstOrDefault(en => en.param == ex.param)?.guard;
                    if (pv != null && pv.sent == "maybe") { seen.Add($"{pn}: maybe sent ({guard})"); continue; }
                    bool present = pv != null && pv.sent == "yes";
                    seen.Add($"{pn}: " + (present ? pv.value : "not sent" + (pv != null ? " (" + pv.value + (guard != null ? ", dropped by " + guard : "") + ")" : "")));
                    if (ex.rule == "absent") { valueChecks++; if (present) failures.Add($"sent on the path {pn} ({Short(pv.where)})"); continue; }
                    if (!present) { valueChecks++; failures.Add($"not sent on the path {pn}{(guard != null ? ": " + guard + " is false there" : "")}{(pv != null ? " (value " + pv.value + ", " + Short(pv.where) + ")" : "")}"); continue; }
                    if (string.IsNullOrEmpty(ex.rule) || RuntimeRule(ex.rule) || pv.raw == null || !pv.raw.Known) continue;
                    var rr = RuleEvaluator.Evaluate(ex.rule, true, Plain(pv.raw.Value), null);
                    if (rr.Verdict == RuleVerdict.Skip) continue;
                    valueChecks++;
                    if (rr.Verdict == RuleVerdict.Fail) failures.Add($"value {pv.value} on the path {pn} ({Short(pv.where)}) breaks {ex.rule}");
                }
                x.code = string.Join("; ", seen.Distinct()) + " — " + scope;
                x.verdict = failures.Count > 0 ? ScanVerdict.Fail : ScanVerdict.Pass;
                x.checkedAs = valueChecks > 0 ? "value" : "presence";
                x.detail = failures.Count > 0 ? string.Join(" | ", failures.Distinct()) : RuntimeRule(ex.rule) ? "the rule compares with the running game: the Live Validator and WP-U2 judge the value" : null;
                return x;
            }

            // ---------------------------------------------------------------- unlock flow

            public void Unlocks(List<ExpectationResult> r)
            {
                foreach (var u in m_s.Unlocks.unlocks)
                {
                    var exp = $"unlock level {u.unlockLevel}{(u.untilLevel != null ? " until " + u.untilLevel : "")}{(string.IsNullOrEmpty(u.lockedLabel) ? "" : ", label \"" + u.lockedLabel + "\"")}{(string.IsNullOrEmpty(u.tutorial) ? "" : ", tutorial " + u.tutorial)}";
                    var x = New("unlock_flow:" + u.feature, "unlock_flow", m_s.UnlocksRev, u.row, "unlock", u.feature, exp);
                    r.Add(x);
                    var b = m_b.Unlock(u.feature);
                    if (b == null) { x.verdict = ScanVerdict.NotFound; x.code = "the scanner has no binding for this feature (QA: add it to the game's scan bindings)"; continue; }
                    var parts = b.Constant.Split('.');
                    var cv = m_scan.Index.Const(parts[0], parts[1]);
                    if (cv != null) x.where.Add(cv.Where);
                    var conds = m_scan.ConditionLevels(b.File, b.Constant, m_b.MaxLevel);
                    if (conds.Count == 0) { x.verdict = ScanVerdict.NotFound; x.code = $"{b.Constant} is not used in {b.File}"; continue; }
                    var failures = new List<string>(); var code = new List<string>();
                    foreach (var c in conds)
                    {
                        x.where.Add(c.Where);
                        if (c.Unknown) { failures.Add($"can't evaluate {c.Text} ({Short(c.Where)})"); continue; }
                        var on = b.Polarity == UnlockPolarity.Unlocked ? c.Levels : new SortedSet<int>(Enumerable.Range(1, m_b.MaxLevel).Where(l => !c.Levels.Contains(l)));
                        if (on.Count == 0) { failures.Add($"never unlocked in levels 1-{m_b.MaxLevel} ({c.Text}, {Short(c.Where)})"); continue; }
                        int first = on.Min, last = on.Max;
                        int? until = last < m_b.MaxLevel ? last : (int?)null;
                        bool gaps = on.Count != last - first + 1;
                        code.Add($"{(b.Polarity == UnlockPolarity.Locked ? "locked while" : "on while")} {c.Text} → unlocks at {first}{(until != null ? " until " + until : "")}{(gaps ? " (with gaps)" : "")} ({Short(c.Where)}{(cv != null ? "; " + b.Constant + " = " + cv.Show + " at " + Short(cv.Where) : "")})");
                        if (first != u.unlockLevel) failures.Add($"unlocks at level {first} in the code, the spec says {u.unlockLevel}");
                        if (until != u.untilLevel) failures.Add($"ends at {(until?.ToString() ?? "never")} in the code, the spec says {(u.untilLevel?.ToString() ?? "never")}");
                    }
                    if (b.LabelMember != null && !string.IsNullOrEmpty(u.lockedLabel))
                    {
                        var labels = m_scan.Assignments(b.File, b.LabelMember);
                        x.where.AddRange(labels.Select(l => l.where));
                        var known = labels.Where(l => l.value.Known).ToList();
                        if (labels.Count == 0) failures.Add($"no text is assigned to {b.LabelMember} in {b.File}");
                        else if (known.Count > 0 && !known.Any(l => CVal.Fmt(l.value.Value) == u.lockedLabel)) failures.Add($"the lock label is {string.Join(" / ", known.Select(l => l.value.Show))} in the code, the spec says \"{u.lockedLabel}\"");
                        code.Add("label " + string.Join(" / ", labels.Select(l => l.value.Show + " (" + Short(l.where) + ")")));
                    }
                    if (b.TutorialFile != null && !string.IsNullOrEmpty(u.tutorial))
                    {
                        var tc = m_scan.ConditionLevels(b.TutorialFile, b.Constant, m_b.MaxLevel);
                        x.where.AddRange(tc.Select(t => t.Where));
                        if (tc.Count == 0) failures.Add($"the tutorial condition in {b.TutorialFile} doesn't use {b.Constant}");
                        foreach (var t in tc.Where(t => !t.Unknown))
                        {
                            code.Add($"tutorial at level {string.Join(",", t.Levels)} ({Short(t.Where)})");
                            if (!(t.Levels.Count == 1 && t.Levels.Min == u.unlockLevel)) failures.Add($"the tutorial runs at level {string.Join(",", t.Levels)}, not at the unlock level {u.unlockLevel}");
                        }
                        if (b.TutorialPrefKey != null)
                        {
                            var kp = b.TutorialPrefKey.Split('.');
                            var key = m_scan.Index.Const(kp[0], kp[1]);
                            var reads = key != null && key.Known ? m_f.prefs.Where(p => p.key == CVal.Fmt(key.Value) && p.op.StartsWith("Get") && p.where.Contains("/" + b.TutorialFile + ":")).ToList() : new List<PrefFact>();
                            if (reads.Count == 0) failures.Add($"the tutorial flag {b.TutorialPrefKey} is not read in {b.TutorialFile}");
                            else code.Add($"flag {CVal.Fmt(key.Value)} read at {string.Join(", ", reads.Select(p => Short(p.where)))}");
                        }
                    }
                    x.code = string.Join("; ", code);
                    x.verdict = failures.Count > 0 ? ScanVerdict.Fail : ScanVerdict.Pass;
                    x.checkedAs = "value";
                    x.detail = (failures.Count > 0 ? string.Join(" | ", failures.Distinct()) + ". " : "") + $"before/after ({u.before} → {u.after}) are screen states: the Live Validator judges them (WP-V4)";
                    x.where = x.where.Distinct().ToList();
                }
            }

            // ---------------------------------------------------------------- IAP

            public void Iap(List<ExpectationResult> r)
            {
                var iap = m_s.Iap;
                foreach (var p in iap.products)
                {
                    var x = New("iap_spec:product:" + p.id, "iap_spec", m_s.IapRev, "products/" + p.id, "iap.product", p.id,
                                $"{p.type}, payout {p.payout}, title \"{p.title}\", price {p.priceRule}");
                    r.Add(x);
                    var f = m_f.products.FirstOrDefault(q => q.id == p.id);
                    if (f == null) { x.verdict = ScanVerdict.NotFound; x.code = "not in the IAP catalog " + m_b.IapCatalog + (m_f.products.Count > 0 ? " (it has " + string.Join(", ", m_f.products.Select(q => q.id)) + ")" : ""); continue; }
                    x.where.Add(f.where);
                    x.where.AddRange(m_scan.StringWhere(p.id).Take(5));
                    var failures = new List<string>();
                    if (!string.IsNullOrEmpty(p.type) && p.type != f.type) failures.Add($"type {f.type} in the catalog, the spec says {p.type}");
                    if (!string.IsNullOrEmpty(p.title) && p.title != f.title) failures.Add($"title \"{f.title}\" in the catalog, the spec says \"{p.title}\"");
                    if (!string.IsNullOrEmpty(p.payout) && !f.payout.Contains(p.payout)) failures.Add($"payout {string.Join(", ", f.payout)} in the catalog, the spec says {p.payout}");
                    if (!string.IsNullOrEmpty(p.priceRule))
                    {
                        var rr = RuleEvaluator.Evaluate(p.priceRule, f.price != null, f.price, null);
                        if (rr.Verdict == RuleVerdict.Fail) failures.Add($"catalog price \"{f.price}\" breaks {p.priceRule}");
                    }
                    x.code = $"{f.type}, payout {string.Join(", ", f.payout)}, title \"{f.title}\", catalog price \"{f.price}\"";
                    x.verdict = failures.Count > 0 ? ScanVerdict.Fail : ScanVerdict.Pass; x.checkedAs = "value";
                    x.detail = (failures.Count > 0 ? string.Join(" | ", failures) + ". " : "") + "the price a player sees comes from the store at runtime";
                }
                foreach (var ep in iap.entryPoints)
                {
                    var x = New("iap_spec:entry:" + ep.screen, "iap_spec", m_s.IapRev, "entryPoints/" + ep.screen, "iap.entry", ep.screen + " " + ep.path,
                                $"button {ep.path} for {ep.product}; reachable by a player: {ep.reachableByPlayer}");
                    r.Add(x);
                    var b = m_b.EntryPoint(ep.screen);
                    if (b == null) { x.verdict = ScanVerdict.NotFound; x.code = "the scanner has no binding for this screen"; continue; }
                    var buttons = m_f.buttons.Where(q => q.prefab == b.Prefab).ToList();
                    if (buttons.Count == 0) { x.verdict = ScanVerdict.NotFound; x.code = "no button in " + b.Prefab; continue; }
                    var failures = new List<string>(); var code = new List<string>();
                    if (!string.IsNullOrEmpty(ep.path) && !ep.path.StartsWith("("))
                    {
                        var at = buttons.Where(q => q.path == ep.path).ToList();
                        if (at.Count == 0) failures.Add($"no button at {ep.path} in {Short(b.Prefab)}");
                        else
                        {
                            x.where.AddRange(at.Select(q => q.where));
                            var bound = at.Where(q => q.method != null).ToList();
                            if (bound.Count == 0) failures.Add($"{ep.path} has no click binding");
                            else if (!bound.All(q => q.resolves)) failures.Add($"{ep.path} is bound to a method that doesn't exist: {string.Join(", ", bound.Where(q => !q.resolves).Select(q => q.method))}");
                            code.Add($"{ep.path} → {string.Join(", ", bound.Select(q => q.method))}");
                        }
                    }
                    bool reachable = false;
                    if (b.OpenerType != null)
                    {
                        var calls = m_scan.CallsOf(b.OpenerType, b.OpenerMethod);
                        reachable |= calls.Count > 0;
                        x.where.AddRange(calls.Select(q => q.Where));
                        code.Add(calls.Count == 0 ? $"nothing calls {b.OpenerType}.{b.OpenerMethod}" : $"{b.OpenerType}.{b.OpenerMethod} is called at {string.Join(", ", calls.Select(q => Short(q.Where)))}");
                    }
                    if (b.Method != null)
                    {
                        var bound = m_f.buttons.Where(q => q.prefab == b.Prefab && q.method == b.Method).ToList();
                        var listeners = m_f.listeners.Where(q => q.text.Contains(b.Method)).ToList();
                        reachable |= bound.Count > 0 || listeners.Count > 0;
                        x.where.AddRange(bound.Select(q => q.where).Concat(listeners.Select(q => q.where)));
                        code.Add(bound.Count + listeners.Count == 0 ? $"no button in {Short(b.Prefab)} is bound to {b.Method}" : $"{b.Method} is bound at {string.Join(", ", bound.Select(q => q.path).Concat(listeners.Select(q => Short(q.where))))}");
                    }
                    var want = (ep.reachableByPlayer ?? "").Trim().ToLowerInvariant();
                    if (want == "yes" && !reachable) failures.Add("the spec says a player can reach it; nothing in the code opens it");
                    if (want == "no" && reachable) failures.Add("the spec says a player can't reach it; the code opens it");
                    x.code = string.Join("; ", code);
                    x.verdict = failures.Count > 0 ? ScanVerdict.Fail : ScanVerdict.Pass; x.checkedAs = "value";
                    x.detail = failures.Count > 0 ? string.Join(" | ", failures) : null;
                    if (x.where.Count == 0) x.where.Add(b.Prefab);
                    x.where = x.where.Distinct().ToList();
                }
                foreach (var kv in iap.outcomes)
                {
                    var o = kv.Value;
                    var x = New("iap_spec:outcome:" + kv.Key, "iap_spec", m_s.IapRev, "outcomes/" + kv.Key, "iap.outcome", "purchase " + kv.Key,
                                $"notice \"{(o.notice ?? "").Replace("\n", "\\n")}\"{(o.flags.Count > 0 ? ", " + string.Join(", ", o.flags.Select(f => f.Key + " " + f.Value)) : "")}{(o.events.Count > 0 ? ", events " + string.Join(", ", o.events) : "")}");
                    r.Add(x);
                    var failures = new List<string>(); var missing = new List<string>(); var code = new List<string>();
                    if (!string.IsNullOrEmpty(o.notice))
                    {
                        var at = m_scan.StringWhere(o.notice);
                        if (at.Count == 0) missing.Add("the notice text is not in the code");
                        else { x.where.AddRange(at); code.Add($"notice at {string.Join(", ", at.Select(Short))}"); }
                    }
                    foreach (var fl in o.flags)
                    {
                        var writes = m_scan.MemberUses(fl.Key).Where(u => u.Write).ToList();
                        if (writes.Count == 0) { missing.Add($"nothing sets {fl.Key}"); continue; }
                        var ok = writes.Where(w => w.Value != null && w.Value.Known && RuleEvaluator.Evaluate(fl.Value, true, w.Value.Value, null).Verdict == RuleVerdict.Pass).ToList();
                        if (ok.Count == 0) failures.Add($"{fl.Key} is never set to satisfy {fl.Value} (set to {string.Join(", ", writes.Select(w => w.Value?.Show))})");
                        else { x.where.AddRange(ok.Select(w => w.Where)); code.Add($"{fl.Key} = {string.Join(", ", ok.Select(w => w.Value.Show + " (" + Short(w.Where) + ")"))}"); }
                    }
                    foreach (var ev in o.events)
                    {
                        if (Sites(ev, out var s)) { code.Add($"{ev} sent at {string.Join(", ", s.Select(q => Short(q.where)))}"); x.where.AddRange(s.Select(q => q.where)); }
                        else missing.Add($"no call site sends {ev}");
                    }
                    x.code = string.Join("; ", code);
                    x.verdict = failures.Count > 0 ? ScanVerdict.Fail : missing.Count > 0 ? ScanVerdict.NotFound : ScanVerdict.Pass;
                    x.checkedAs = "exists";
                    x.detail = failures.Concat(missing).Any() ? string.Join(" | ", failures.Concat(missing)) : "that the notice, flag and event come together after a purchase is behaviour: the Live Validator judges it (WP-V5)";
                    x.where = x.where.Distinct().ToList();
                }
                if (iap.adsWithRemoveAds != null)
                {
                    var a = iap.adsWithRemoveAds;
                    var x = New("iap_spec:ads", "iap_spec", m_s.IapRev, "adsWithRemoveAds", "iap.ads", "ads with Remove Ads owned",
                                $"interstitial {a.interstitial}, banner {a.banner}");
                    r.Add(x);
                    var flags = iap.outcomes.Values.SelectMany(o => o.flags.Keys).Distinct().ToList();
                    var names = new List<string>(flags);
                    foreach (var fl in flags) names.AddRange(m_scan.MemberUses(fl).Where(u => !u.Write && u.AssignedTo != null).Select(u => u.AssignedTo));
                    names = names.Distinct().ToList();
                    var reads = names.SelectMany(n => m_scan.MemberUses(n).Where(u => !u.Write && m_b.AdsGateFiles.Any(g => u.Where.Contains("/" + g + ":")))).ToList();
                    x.where.AddRange(reads.Select(u => u.Where));
                    bool wantsBlock = (a.interstitial ?? "").StartsWith("block") || (a.banner ?? "").StartsWith("hid");
                    if (wantsBlock && reads.Count == 0)
                    {
                        x.verdict = ScanVerdict.Fail;
                        x.code = $"the ad gate ({string.Join(", ", m_b.AdsGateFiles)}) never reads {string.Join(" or ", names)}";
                        x.detail = "with Remove Ads owned, the code still shows interstitials and the banner";
                    }
                    else
                    {
                        x.verdict = ScanVerdict.Pass;
                        x.code = reads.Count == 0 ? "the spec doesn't ask the ads to change" : $"the ad gate reads {string.Join(", ", reads.Select(u => Short(u.Where)))}";
                    }
                    x.checkedAs = "exists";
                    if (x.where.Count == 0) x.where.AddRange(m_b.AdsGateFiles);
                }
            }

            public IEnumerable<string> Unexpected()
            {
                // WP-PICK (D-063): every event the code sends is in the event catalog; those not picked are not tested by choice
                var planned = (m_s.Tracking?.events ?? new List<EventSpec>()).Where(e => !e.notTested).Select(e => e.name).ToList();
                var notPicked = m_sites.Keys.Where(k => !planned.Any(p => p == k || EventNames.Matches(k, p))).OrderBy(k => k, StringComparer.Ordinal).ToList();
                if (notPicked.Count > 0)
                    yield return $"{notPicked.Count} events in the game code are not tested (not picked, or unticked): {string.Join(", ", notPicked)}";
                foreach (var t in m_f.tracking.Where(t => t.@event == null && t.pattern == null))
                    yield return $"an event whose name is built at runtime: {t.eventFrom} ({Short(t.where)})";
                if (m_s.Tracking == null) yield break;
                foreach (var e in m_s.Tracking.events.Where(e => !e.notTested))
                {
                    if (!Sites(e.name, out var sites)) continue;
                    var spec = new HashSet<string>(e.@params.Select(p => p.name));
                    foreach (var extra in sites.SelectMany(s => s.entries).Where(en => !spec.Contains(en.param)).Select(en => en.param + " (" + Short(en.where) + ")").Distinct())
                        yield return $"param {e.name}.{extra} is sent but not in the spec";
                }
            }
        }
    }

    /// Planted expectations through the same compare (RULES R8.2): each one disagrees with the code on purpose and
    /// must come out FAIL or NOT FOUND, otherwise the scanner can't be trusted.
    public static class ScanControls
    {
        public static List<ControlResult> Run(SourceScan scan, SpecSet specs, IScanBindings b, List<ExpectationResult> baseline)
        {
            var r = new List<ControlResult>();
            ExpectationResult Pick(Func<ExpectationResult, bool> p) => baseline.FirstOrDefault(e => e.verdict == ScanVerdict.Pass && p(e));

            void Control(string name, string planted, string id, ScanVerdict expected, Action<SpecSet> plant)
            {
                var cr = new ControlResult { name = name, planted = planted, id = id, expected = Label(expected) };
                if (id == null) { cr.actual = "not run: nothing to plant it on"; r.Add(cr); return; }
                var copy = specs.Clone(); plant(copy);
                var got = ExpectationCompare.Compare(scan, copy, b).FirstOrDefault(e => e.id == id);
                cr.actual = got == null ? "(row missing)" : got.Verdict + (got.detail != null ? ": " + got.detail : "");
                cr.matched = got != null && got.verdict == expected;
                r.Add(cr);
            }

            var unlock = Pick(e => e.kind == "unlock");
            Control("unlock level + 1", unlock == null ? null : unlock.what + " unlockLevel + 1", unlock?.id, ScanVerdict.Fail,
                    s => s.Unlocks.unlocks.First(u => "unlock_flow:" + u.feature == unlock.id).unlockLevel += 1);

            var valueParam = Pick(e => e.kind == "param" && e.checkedAs == "value" && e.expected.Contains(", =") );
            Control("param value", valueParam == null ? null : valueParam.what + " rule =qa_planted", valueParam?.id, ScanVerdict.Fail,
                    s => ParamOf(s, valueParam.what).rule = "=qa_planted");

            // an in: rule without one of the values the code really sends
            var inRule = Pick(e => e.kind == "param" && e.checkedAs == "value" && e.expected.Contains("in:") && SentValues(scan, e.what).Count > 0);
            string dropped = inRule == null ? null : SentValues(scan, inRule.what)[0];
            Control("narrowed in: rule", inRule == null ? null : $"{inRule.what} in: without \"{dropped}\"", inRule?.id, ScanVerdict.Fail,
                    s => { var p = ParamOf(s, inRule.what); var opts = p.rule.Substring(3).Split('|').Where(o => !RuleEvaluator.SameValue(o, dropped)).ToList(); p.rule = "in:" + string.Join("|", opts.DefaultIfEmpty("qa_planted")); p.conditions.Clear(); });

            var typed = Pick(e => e.kind == "param" && e.checkedAs == "value" && e.expected.Contains(", long"));
            Control("param type", typed == null ? null : typed.what + " type string", typed?.id, ScanVerdict.Fail,
                    s => ParamOf(s, typed.what).type = "string");

            var ev = Pick(e => e.kind == "event");
            Control("required param missing", ev == null ? null : ev.what + ".qa_planted_param (required)", ev == null ? null : $"tracking_plan:param:{ev.what}.qa_planted_param", ScanVerdict.Fail,
                    s => s.Tracking.Event(ev.what).@params.Add(new ParamSpec { name = "qa_planted_param", required = true, type = "string", rule = "any", row = "planted" }));

            // kit 0.2.0: planted only when the game has a tracking plan (a new game has none before S4)
            Control("event not in the code", "event qa_planted_event", specs.Tracking == null ? null : "tracking_plan:event:qa_planted_event", ScanVerdict.NotFound,
                    s => s.Tracking.events.Add(new EventSpec { name = "qa_planted_event", row = "planted" }));

            var sc = Pick(e => e.kind == "scenario" && e.checkedAs == "value" && !e.expected.StartsWith("absent"));
            Control("scenario value", sc == null ? null : sc.what + " rule =qa_planted", sc?.id, ScanVerdict.Fail,
                    s => ScenarioOf(s, sc.id).rule = "=qa_planted");

            var prod = Pick(e => e.kind == "iap.product");
            Control("product id", "product com.qa.planted", prod == null ? null : "iap_spec:product:com.qa.planted", ScanVerdict.NotFound,
                    s => s.Iap.products.First(p => "iap_spec:product:" + p.id == prod.id).id = "com.qa.planted");

            var outc = Pick(e => e.kind == "iap.outcome" && e.expected.StartsWith("notice \"") && !e.expected.StartsWith("notice \"\""));
            Control("notice text", outc == null ? null : outc.what + " notice + \" (planted)\"", outc?.id, ScanVerdict.NotFound,
                    s => { var o = s.Iap.outcomes[outc.id.Substring("iap_spec:outcome:".Length)]; o.notice += " (planted)"; o.flags.Clear(); o.events.Clear(); });

            var entry = Pick(e => e.kind == "iap.entry" && e.expected.EndsWith(": no"));
            Control("entry point reachable", entry == null ? null : entry.what + " reachableByPlayer yes", entry?.id, ScanVerdict.Fail,
                    s => s.Iap.entryPoints.First(p => "iap_spec:entry:" + p.screen == entry.id).reachableByPlayer = "yes");
            return r;
        }

        static string Label(ScanVerdict v) => v == ScanVerdict.Pass ? "PASS" : v == ScanVerdict.Fail ? "FAIL" : "NOT FOUND";

        /// The known values the code sends for "event.param" on its paths.
        static List<string> SentValues(SourceScan scan, string what)
        {
            var dot = what.IndexOf('.'); var ev = what.Substring(0, dot); var pn = what.Substring(dot + 1);
            return scan.Facts.tracking.Where(t => t.@event == ev).SelectMany(t => t.paths)
                .Select(pf => pf.@params.TryGetValue(pn, out var pv) && pv.sent == "yes" && pv.raw != null && pv.raw.Known ? CVal.Fmt(ExpectationCompare.Plain(pv.raw.Value)) : null)
                .Where(v => v != null).Distinct().ToList();
        }

        static ParamSpec ParamOf(SpecSet s, string what)
        {
            var dot = what.IndexOf('.');
            return s.Tracking.Event(what.Substring(0, dot)).@params.First(p => p.name == what.Substring(dot + 1));
        }

        static ScenarioExpect ScenarioOf(SpecSet s, string id)
        {
            // tracking_plan:scenario:<scenario>/<step>/<event>.<param>
            var rest = id.Substring("tracking_plan:scenario:".Length).Split('/');
            var sc = s.Tracking.scenarios.First(x => x.id == rest[0]);
            var st = sc.steps.First(x => x.step == rest[1]);
            var dot = rest[2].IndexOf('.');
            return st.expects.First(x => x.@event == rest[2].Substring(0, dot) && (x.param ?? "") == rest[2].Substring(dot + 1));
        }

        /// The NUnit control UNIT-SCAN-901: the hint unlock row with its level planted + 1.
        public static ExpectationResult PlantedUnlock(SourceScan scan, SpecSet specs, IScanBindings b, string feature, int plus)
        {
            var copy = specs.Clone();
            var u = copy.Unlocks.unlocks.First(x => x.feature == feature);
            u.unlockLevel += plus;
            return ExpectationCompare.Compare(scan, copy, b).First(e => e.id == "unlock_flow:" + feature);
        }
    }
}
#endif
