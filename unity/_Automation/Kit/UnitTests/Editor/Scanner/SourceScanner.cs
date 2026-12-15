#if QA_AUTOMATION
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace QA.Automation.UnitTests.Scanner
{
    public sealed class MemberUse { public bool Write; public CVal Value; public string Where, AssignedTo; public CsFile File; }
    public sealed class LevelCondition { public SortedSet<int> Levels = new SortedSet<int>(); public bool Unknown; public string Text, Where; }

    /// The C# half of the scan: parses the game's source roots and turns them into facts (RULES R16.2).
    public sealed class SourceScan
    {
        public CodeIndex Index = new CodeIndex();
        public CodeFacts Facts;
        public readonly List<(string value, string where)> Strings = new List<(string, string)>();
        readonly IScanBindings m_b;

        SourceScan(IScanBindings b, CodeFacts facts) { m_b = b; Facts = facts; }

        /// projectRoot: the folder that holds Assets/. reflected: "Type.NAME" → compiled value (may be empty).
        public static SourceScan Run(string projectRoot, IScanBindings b, ISet<string> defines, IDictionary<string, object> reflected, CodeFacts facts, ISet<string> ambiguous = null)
        {
            var s = new SourceScan(b, facts);
            s.Index.LevelNames = new HashSet<string>(b.LevelNames);
            foreach (var kv in reflected) s.Index.Reflected[kv.Key] = kv.Value;
            if (ambiguous != null) s.Index.AmbiguousReflected.UnionWith(ambiguous);
            foreach (var root in b.SourceRoots)
            {
                var dir = Path.Combine(projectRoot, root);
                if (!Directory.Exists(dir)) { facts.unparsed.Add(new UnparsedFact { where = root, what = "source root not found" }); continue; }
                foreach (var file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
                {
                    var rel = file.Substring(projectRoot.Length).TrimStart('\\', '/').Replace('\\', '/');
                    try { s.Index.Add(CsFile.Parse(rel, File.ReadAllText(file), defines)); facts.filesParsed++; }
                    catch (CsParseException e) { facts.unparsed.Add(new UnparsedFact { where = e.File + ":" + e.Line, what = e.What }); }
                }
            }
            foreach (var f in s.Index.Files)
                foreach (var t in f.Tokens) if (t.Kind == CsTokenKind.String) s.Strings.Add((t.Value, f.Where(t.Line)));
            s.Tracking(); s.Prefs(); s.Listeners(); s.SourceConstants();
            return s;
        }

        EvalEnv BaseEnv(CsFile f, CsMethod m)
        {
            var env = new EvalEnv(f, m);
            if (m != null) foreach (var p in m.Params) env.Params[p.Name] = CVal.U(Index.FirebaseType(p.Type), "runtime: param " + p.Name);
            return env;
        }

        // ---------------------------------------------------------------- tracking call sites

        void Tracking()
        {
            foreach (var sink in m_b.Sinks)
                foreach (var c in Index.Calls(sink.Key))
                {
                    try { Site(c, sink.Value); }
                    catch (CsParseException e) { Facts.unparsed.Add(new UnparsedFact { where = e.File + ":" + e.Line, what = e.What }); }
                    catch (Exception e) { Facts.unparsed.Add(new UnparsedFact { where = c.Where, what = "tracking site: " + e.GetType().Name + ": " + e.Message }); }
                }
        }

        void Site(CsCall c, SinkBinding sink)
        {
            var f = c.File; var m = c.Method;
            if (c.Args.Count <= sink.NameArg || m == null) return;
            if (sink.ExcludeReceivers.Contains(c.Receiver)) return;
            var nameArg = c.Args[sink.NameArg];
            if (nameArg.Start == nameArg.End && f[nameArg.Start].Kind == CsTokenKind.Ident && m.Params.Any(p => p.Name == f[nameArg.Start].Text))
            { Facts.forwarders++; return; }                                                   // passes its caller's event on
            var nameVal = Index.Eval(BaseEnv(f, m), nameArg.Start, nameArg.End);
            var fact = new TrackingFact
            {
                @event = nameVal.Known ? nameVal.Value as string : null,
                eventFrom = nameVal.Known ? nameVal.How : nameVal.How + (nameVal.Pattern != null ? " pattern \"" + nameVal.Pattern + "\"" : ""),
                where = c.Where, sink = c.Name, method = m.Id,
                pattern = nameVal.Known ? null : nameVal.Pattern,
                // Athena's TrackEvent*(…, allAgents: true) reaches the UA agent (Adjust) too (KB section 11)
                allAgents = c.Args.Select((a, i) => (a, i)).Any(x => (x.a.Name == "allAgents" || (x.a.Name == null && x.i > Math.Max(sink.NameArg, sink.ParamsArg))) && f.Text(x.a.Start, x.a.End).Trim() == "true"),
            };
            var entries = new List<(string key, int keyAt, int vs, int ve)>();
            if (sink.ParamsArg >= 0 && c.Args.Count > sink.ParamsArg)
            {
                var pa = c.Args[sink.ParamsArg];
                if (f.Is(pa.Start, "new")) Initializer(f, InitializerBrace(f, pa.Start, pa.End), entries);
                else if (pa.Start == pa.End && f[pa.Start].Kind == CsTokenKind.Ident)
                {
                    var name = f[pa.Start].Text;
                    if (m.Params.Any(p => p.Name == name))
                        Facts.unparsed.Add(new UnparsedFact { where = c.Where, what = $"the params of '{fact.@event}' come from the caller ({name}): not traced" });
                    else LocalDictionary(f, m, name, c.Index, entries);
                }
                else Facts.unparsed.Add(new UnparsedFact { where = c.Where, what = "params argument not understood: " + f.Text(pa.Start, pa.End) });
            }
            var sinkGuards = f.Guards(c.Index);
            var entryGuards = entries.Select(en => f.Guards(en.keyAt).Where(g => !sinkGuards.Any(x => x.Start == g.Start && x.Negated == g.Negated)).ToList()).ToList();
            for (int i = 0; i < entries.Count; i++)
                fact.entries.Add(new EntryFact
                {
                    param = entries[i].key, where = f.Where(f[entries[i].keyAt].Line),
                    guard = entryGuards[i].Count == 0 ? null : string.Join(" && ", entryGuards[i].Select(g => (g.Negated ? "!(" : "(") + f.Text(g.Start, g.End) + ")")),
                });

            foreach (var path in Index.Paths(m))
            {
                var env = new EvalEnv(f, m, path.Env);
                var pf = new PathFact { origins = path.Chain, callers = path.Callers, note = path.Note, originIds = path.ChainIds };
                if (sinkGuards.Any(g => Index.Truth(env, g) == false)) continue;              // the event isn't sent on this path
                for (int i = 0; i < entries.Count; i++)
                {
                    var truths = entryGuards[i].Select(g => Index.Truth(env, g)).ToList();
                    var sent = truths.Any(t => t == false) ? "no" : truths.All(t => t == true) ? "yes" : "maybe";
                    var v = Index.Eval(env, entries[i].vs, entries[i].ve);
                    pf.@params[entries[i].key] = new ParamValueFact
                    {
                        sent = sent, value = Secrets.MaskValue(v.Show), type = v.Type, how = Secrets.MaskValue(v.How), where = v.Where ?? f.Where(f[entries[i].vs].Line), raw = v,
                    };
                }
                fact.paths.Add(pf);
            }
            Facts.tracking.Add(fact);
        }

        /// The '{' of "new Dictionary<string, object>() { … }" in [s, e], or -1.
        static int InitializerBrace(CsFile f, int s, int e)
        {
            for (int k = s + 1; k <= e; k++)
            {
                if (f.Is(k, "{")) return k;
                if (f.Is(k, "(") || f.Is(k, "[")) { k = f.Match(k); continue; }
                if (f.Is(k, "<")) { int g = f.GenericClose(k, e); if (g > 0) { k = g; continue; } }
            }
            return -1;
        }

        void Initializer(CsFile f, int open, List<(string, int, int, int)> entries)
        {
            if (open < 0) return;
            foreach (var (s, e) in f.SplitTop(open + 1, f.Match(open) - 1))
            {
                if (e < s) continue;
                if (f.Is(s, "{") && f.Match(s) == e)
                {
                    var kv = f.SplitTop(s + 1, e - 1);
                    if (kv.Count == 2) entries.Add((Key(f, kv[0].s, kv[0].e), kv[0].s, kv[1].s, kv[1].e));
                    else Facts.unparsed.Add(new UnparsedFact { where = f.Where(f[s].Line), what = "dictionary entry with " + kv.Count + " parts" });
                }
                else if (f.Is(s, "[") && f.Is(f.Match(s) + 1, "="))
                    entries.Add((Key(f, s + 1, f.Match(s) - 1), s + 1, f.Match(s) + 2, e));
                else Facts.unparsed.Add(new UnparsedFact { where = f.Where(f[s].Line), what = "initializer entry not understood: " + f.Text(s, e) });
            }
        }

        string Key(CsFile f, int s, int e)
        {
            var v = Index.Eval(new EvalEnv(f, f.MethodAt(s)), s, e);
            return v.Known && v.Value is string k ? k : "?" + f.Text(s, e);
        }

        void LocalDictionary(CsFile f, CsMethod m, string name, int before, List<(string, int, int, int)> entries)
        {
            bool found = false;
            for (int k = m.BodyStart; k < before; k++)
            {
                if (f[k].Kind != CsTokenKind.Ident || f[k].Text != name || f.Is(k - 1, ".")) continue;
                if (f.Is(k + 1, "=") && f.Is(k + 2, "new")) { found = true; Initializer(f, InitializerBrace(f, k + 2, f.ExpressionEnd(k + 2, m.BodyEnd) + 1), entries); }
                else if (f.Is(k + 1, "[") && f.Is(f.Match(k + 1) + 1, "="))
                {
                    int close = f.Match(k + 1), vs = close + 2;
                    entries.Add((Key(f, k + 2, close - 1), k + 2, vs, f.ExpressionEnd(vs, m.BodyEnd)));
                }
            }
            foreach (var add in Index.Calls("Add").Where(x => x.File == f && x.Method == m && x.Receiver == name && x.Index < before && x.Args.Count == 2))
                entries.Add((Key(f, add.Args[0].Start, add.Args[0].End), add.Args[0].Start, add.Args[1].Start, add.Args[1].End));
            if (!found) Facts.unparsed.Add(new UnparsedFact { where = f.Where(f[before].Line), what = $"dictionary '{name}' is not created in {m.Id}" });
            entries.Sort((a, b) => a.Item2.CompareTo(b.Item2));
        }

        // ---------------------------------------------------------------- PlayerPrefs, listeners, constants

        static readonly HashSet<string> s_prefOps = new HashSet<string> { "GetInt", "GetFloat", "GetString", "SetInt", "SetFloat", "SetString", "HasKey", "DeleteKey" };

        void Prefs()
        {
            foreach (var c in Index.CallsByName.Where(kv => s_prefOps.Contains(kv.Key)).SelectMany(kv => kv.Value))
            {
                if (!(c.Receiver == "PlayerPrefs" || c.Receiver.EndsWith(".PlayerPrefs"))) continue;
                if (c.Args.Count == 0) continue;
                var v = Index.Eval(BaseEnv(c.File, c.Method), c.Args[0].Start, c.Args[0].End);
                Facts.prefs.Add(new PrefFact
                {
                    key = v.Known ? Secrets.MaskValue(CVal.Fmt(v.Value)) : null, pattern = v.Pattern, op = c.Name, where = c.Where,
                });
            }
        }

        void Listeners()
        {
            foreach (var c in Index.Calls("AddListener"))
                if (c.Receiver.EndsWith("onClick") && c.Args.Count == 1)
                    Facts.listeners.Add(new ListenerFact { where = c.Where, text = c.Receiver + ".AddListener(" + c.File.Text(c.Args[0].Start, c.Args[0].End) + ")" });
        }

        void SourceConstants()
        {
            foreach (var d in Index.Consts.Values)
            {
                CVal sv;
                d.Evaluating = true;
                try { sv = Index.Eval(new EvalEnv(d.File, null), d.Start, d.End); } finally { d.Evaluating = false; }
                var key = d.Owner + "." + d.Name;
                bool refl = Index.Reflected.TryGetValue(key, out var rv);
                var shown = refl ? CVal.Fmt(CodeIndex.Norm(rv)) : sv.Known ? CVal.Fmt(sv.Value) : null;
                Facts.constants.Add(new ConstFact
                {
                    name = key, kind = d.Kind, type = d.Type, where = d.Where,
                    value = shown == null ? "(" + Secrets.MaskValue(sv.How) + ")" : Secrets.Mask(d.Name, shown),
                    sourceValue = sv.Known ? Secrets.Mask(d.Name, CVal.Fmt(sv.Value)) : null,
                    source = refl ? "reflection+source" : "source",
                });
                if (refl && sv.Known && (d.Ambiguous || Index.AmbiguousReflected.Contains(key))) Facts.crossCheck.ambiguous++;
                else if (refl && sv.Known)
                {
                    Facts.crossCheck.constants++;
                    var a = CVal.Fmt(CodeIndex.Norm(rv)); var b = CVal.Fmt(sv.Value);
                    bool same = QA.Automation.RuleEvaluator.SameValue(a, b)
                                || (rv is float fl && sv.Value is double sd && fl == (float)sd);          // 0.3f is 0.30000001 as a double
                    if (same) Facts.crossCheck.agree++;
                    else Facts.crossCheck.disagree.Add($"{key} ({d.Where}): compiled {Secrets.Mask(d.Name, a)}, source {Secrets.Mask(d.Name, b)}");
                }
                else if (!refl) Facts.crossCheck.sourceOnly++;
            }
            var declared = new HashSet<string>(Index.Consts.Keys);
            foreach (var kv in Index.Reflected.Where(kv => !declared.Contains(kv.Key)))
            {
                Facts.crossCheck.reflectionOnly++;
                Facts.constants.Add(new ConstFact { name = kv.Key, kind = "const", type = CodeIndex.TypeOfValue(kv.Value), value = Secrets.Mask(kv.Key.Split('.').Last(), CVal.Fmt(CodeIndex.Norm(kv.Value))), where = "(reflection only)", source = "reflection" });
            }
            Facts.constants.Sort((x, y) => string.CompareOrdinal(x.name, y.name));
        }

        // ---------------------------------------------------------------- queries for the compare step

        public IEnumerable<CsFile> FilesNamed(string fileName) => Index.Files.Where(f => f.Path.EndsWith("/" + fileName, StringComparison.Ordinal));

        /// Every condition in fileName that uses the constant, evaluated for levels 1..maxLevel (its && terms that
        /// mention the level; the rest of the condition is not about the level).
        public List<LevelCondition> ConditionLevels(string fileName, string constant, int maxLevel)
        {
            var parts = constant.Split('.'); var type = parts[0]; var name = parts[1];
            var result = new List<LevelCondition>();
            foreach (var f in FilesNamed(fileName))
                for (int k = 0; k < f.Count; k++)
                {
                    if (f[k].Kind != CsTokenKind.Ident || f[k].Text != name) continue;
                    bool qualified = f.Is(k - 1, ".") && k >= 2 && f[k - 2].Text == type;
                    bool own = !f.Is(k - 1, ".") && f.TypeAt(k) == type;
                    if (!qualified && !own) continue;
                    int open = -1;
                    for (int j = k - 1; j >= 0; j--) if (f.Is(j, "(") && f.Match(j) > k) { open = j; break; }
                    var lc = new LevelCondition { Where = f.Where(f[k].Line) };
                    if (open < 0) { lc.Unknown = true; lc.Text = "(no condition around the constant)"; result.Add(lc); continue; }
                    int s = open + 1, e = f.Match(open) - 1;
                    lc.Text = f.Text(s, e);
                    var terms = new List<(int s, int e)>(); int ts = s; bool hasOr = false;
                    for (int j = s; j <= e; j++)
                    {
                        if (f.Is(j, "(") || f.Is(j, "[") || f.Is(j, "{")) { j = f.Match(j); continue; }
                        if (f.Is(j, "||")) hasOr = true;
                        if (f.Is(j, "&&")) { terms.Add((ts, j - 1)); ts = j + 1; }
                    }
                    terms.Add((ts, e));
                    if (hasOr) { lc.Unknown = true; lc.Text += "  (|| in the condition: not evaluated)"; result.Add(lc); continue; }
                    var levelTerms = terms.Where(t => Enumerable.Range(t.s, t.e - t.s + 1).Any(j => f[j].Kind == CsTokenKind.Ident && Index.LevelNames.Contains(f[j].Text))).ToList();
                    if (levelTerms.Count == 0) { lc.Unknown = true; lc.Text += "  (no level in the condition)"; result.Add(lc); continue; }
                    lc.Text = string.Join(" && ", levelTerms.Select(t => f.Text(t.s, t.e)));
                    var m = f.MethodAt(k);
                    for (int level = 1; level <= maxLevel; level++)
                    {
                        var env = BaseEnv(f, m); env.Level = level;
                        bool all = true;
                        foreach (var t in levelTerms)
                        {
                            var v = Index.Eval(env, t.s, t.e);
                            if (!v.Known || !(v.Value is bool b)) { lc.Unknown = true; all = false; break; }
                            if (!b) { all = false; break; }
                        }
                        if (lc.Unknown) break;
                        if (all) lc.Levels.Add(level);
                    }
                    result.Add(lc);
                }
            return result;
        }

        /// Values assigned to a member path, e.g. "_txtLvUnlockHint.text", in fileName.
        public List<(CVal value, string where)> Assignments(string fileName, string member)
        {
            var parts = member.Split('.');
            var r = new List<(CVal, string)>();
            foreach (var f in FilesNamed(fileName))
                for (int k = 0; k + parts.Length * 2 < f.Count; k++)
                {
                    bool match = true;
                    for (int p = 0; p < parts.Length && match; p++)
                        match = f[k + p * 2].Text == parts[p] && (p == parts.Length - 1 || f.Is(k + p * 2 + 1, "."));
                    int eq = k + parts.Length * 2 - 1;
                    if (!match || !f.Is(eq, "=") || f.Is(k - 1, ".")) continue;
                    var m = f.MethodAt(k);
                    r.Add((Index.Eval(BaseEnv(f, m), eq + 1, f.ExpressionEnd(eq + 1, f.Count - 1)), f.Where(f[k].Line)));
                }
            return r;
        }

        /// Every read and write of a member name (a save flag such as HasBoughtRemoveAds).
        public List<MemberUse> MemberUses(string name)
        {
            var r = new List<MemberUse>();
            foreach (var f in Index.Files)
                for (int k = 0; k < f.Count; k++)
                {
                    if (f[k].Kind != CsTokenKind.Ident || f[k].Text != name) continue;
                    if (f.Is(k - 1, "bool") || f.Is(k - 1, "public") || f.Is(k - 1, "private")) continue;    // the declaration
                    bool write = f.Is(k + 1, "=");
                    var m = f.MethodAt(k);
                    var v = write ? Index.Eval(BaseEnv(f, m), k + 2, f.ExpressionEnd(k + 2, f.Count - 1)) : null;
                    string assignedTo = null;                                                // "X = …flag…;" copies the flag into X
                    if (!write)
                    {
                        int s = k; while (s > 0 && !(f.Is(s - 1, ";") || f.Is(s - 1, "{") || f.Is(s - 1, "}"))) s--;
                        if (f[s].Kind == CsTokenKind.Ident && f.Is(s + 1, "=")) assignedTo = f[s].Text;
                    }
                    r.Add(new MemberUse { Write = write, Value = v, Where = f.Where(f[k].Line), File = f, AssignedTo = assignedTo });
                }
            return r;
        }

        /// Calls of type.method from anywhere (qualified by the type, or unqualified inside it).
        public List<CsCall> CallsOf(string type, string method) =>
            Index.Calls(method).Where(c => c.Receiver.Split('.', '(', ')', '?').Contains(type) || (c.Receiver.Length == 0 && c.File.TypeAt(c.Index) == type)).ToList();

        public List<string> StringWhere(string value) => Strings.Where(s => s.value == value).Select(s => s.where).ToList();
    }
}
#endif
