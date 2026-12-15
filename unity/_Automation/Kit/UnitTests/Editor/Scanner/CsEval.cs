#if QA_AUTOMATION
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace QA.Automation.UnitTests.Scanner
{
    public sealed class EnumVal
    {
        public string Type, Member;
        public override string ToString() => Member;
        public override bool Equals(object o) => o is EnumVal e && e.Type == Type && e.Member == Member;
        public override int GetHashCode() => (Type + "." + Member).GetHashCode();
    }

    /// A value the scan could work out, or not. Type is the Firebase-side type (long, double, string, bool) or
    /// "enum:<Type>"; How says where it came from (literal, const X, default of p, runtime: …).
    public sealed class CVal
    {
        public bool Known; public object Value; public string Type; public string How; public string Where; public string Pattern;
        public static CVal K(object v, string type, string how, string where) => new CVal { Known = true, Value = v, Type = type, How = how, Where = where };
        public static CVal U(string type, string how, string where = null) => new CVal { Known = false, Type = type, How = how, Where = where };
        public string Show => Known ? (Value is string s ? "\"" + s + "\"" : Fmt(Value)) : "(" + How + ")";
        public static string Fmt(object v)
        {
            switch (v)
            {
                case null: return "null";
                case string s: return s;
                case bool b: return b ? "True" : "False";
                case double d: return d.ToString("R", CultureInfo.InvariantCulture);
                case IFormattable f: return f.ToString(null, CultureInfo.InvariantCulture);
                default: return v.ToString();
            }
        }
        public override string ToString() => Show;
    }

    public sealed class EvalEnv
    {
        public CsFile File; public CsMethod Method; public Dictionary<string, CVal> Params = new Dictionary<string, CVal>();
        public int? Level; public int Depth;
        public EvalEnv(CsFile f, CsMethod m, Dictionary<string, CVal> ps = null) { File = f; Method = m; if (ps != null) Params = ps; }
        public EvalEnv With(int depth) => new EvalEnv(File, Method, Params) { Level = Level, Depth = depth };
    }

    public sealed class CallPath
    {
        public Dictionary<string, CVal> Env = new Dictionary<string, CVal>();
        public List<string> Chain = new List<string>();        // outermost first: "Type.Method (file:line of the call)"
        public List<string> ChainIds = new List<string>();     // the same, method ids only
        public List<string> Callers = new List<string>();      // callers of the outermost method, one level (not traced)
        public string Note;
    }

    /// Everything the evaluator looks up: parsed files, methods and calls by name, constants, enums.
    public sealed class CodeIndex
    {
        public readonly List<CsFile> Files = new List<CsFile>();
        public readonly Dictionary<string, List<CsMethod>> MethodsByName = new Dictionary<string, List<CsMethod>>();
        public readonly Dictionary<string, List<CsCall>> CallsByName = new Dictionary<string, List<CsCall>>();
        public readonly Dictionary<string, ConstDecl> Consts = new Dictionary<string, ConstDecl>();       // "Type.NAME"
        public readonly Dictionary<string, List<string>> Enums = new Dictionary<string, List<string>>();  // enum type → members
        public readonly Dictionary<string, object> Reflected = new Dictionary<string, object>();          // "Type.NAME" → compiled value
        public readonly HashSet<string> AmbiguousReflected = new HashSet<string>();                     // several compiled types share the simple name
        public HashSet<string> LevelNames = new HashSet<string> { "level", "Level" };
        public const int MaxPaths = 64, MaxDepth = 4;

        public void Add(CsFile f)
        {
            Files.Add(f);
            foreach (var m in f.Methods) { if (!MethodsByName.TryGetValue(m.Name, out var l)) MethodsByName[m.Name] = l = new List<CsMethod>(); l.Add(m); }
            foreach (var c in f.Calls) { if (!CallsByName.TryGetValue(c.Name, out var l)) CallsByName[c.Name] = l = new List<CsCall>(); l.Add(c); }
            foreach (var t in f.Types.Where(t => t.Kind == "enum")) Enums[t.Name] = t.EnumMembers;
            FindConsts(f);
        }

        void FindConsts(CsFile f)
        {
            for (int k = 0; k + 3 < f.Count; k++)
            {
                bool isConst = f.Is(k, "const"), isStatic = f.Is(k, "static");
                if (!isConst && !isStatic) continue;
                if (f.MethodAt(k) != null) continue;                                          // local const
                int j = k + 1; bool ro = false;
                while (f.Is(j, "readonly") || f.Is(j, "static") || f.Is(j, "public") || f.Is(j, "private") || f.Is(j, "internal") || f.Is(j, "protected") || f.Is(j, "new")) { if (f.Is(j, "readonly")) ro = true; j++; }
                if (isStatic && f.Is(k - 1, "readonly")) ro = true;
                int typeStart = j;
                // type tokens then NAME =
                while (j + 1 < f.Count && !(f[j].Kind == CsTokenKind.Ident && f.Is(j + 1, "=")))
                {
                    if (f.Is(j, ";") || f.Is(j, "(") || f.Is(j, "{") || f.Is(j, "=>")) { j = -1; break; }
                    j++;
                }
                if (j < 0 || j + 1 >= f.Count || j == typeStart) continue;
                var type = f.Text(typeStart, j - 1);
                if (type.Contains("class") || type.Contains("event")) continue;
                while (true)
                {
                    var name = f[j].Text; int s = j + 2; int e = f.ExpressionEnd(s, f.Count - 1);
                    var owner = f.TypeAt(k);
                    var key = owner + "." + name;
                    if (Consts.TryGetValue(key, out var seen)) { if (seen.File != f || seen.Line != f[j].Line) seen.Ambiguous = true; }
                    else
                        Consts[key] = new ConstDecl { File = f, Owner = owner, Name = name, Type = type, Start = s, End = e, Line = f[j].Line, Kind = isConst ? "const" : ro ? "readonly" : "static" };
                    if (f.Is(e + 1, ",") && f[e + 2].Kind == CsTokenKind.Ident && f.Is(e + 3, "=")) { j = e + 2; continue; }
                    break;
                }
                k = j;
            }
        }

        public List<CsCall> Calls(string name) => CallsByName.TryGetValue(name, out var l) ? l : new List<CsCall>();

        /// Calls that reach method m: same name, compatible arguments; when several types declare the name, the
        /// receiver (or the caller's own type) must name m's type.
        public List<CsCall> CallsTo(CsMethod m)
        {
            var decls = MethodsByName.TryGetValue(m.Name, out var d) ? d : new List<CsMethod>();
            bool ambiguous = decls.Select(x => x.TypeName).Distinct().Count() > 1;
            var names = new HashSet<string>(m.Params.Select(p => p.Name));
            return Calls(m.Name).Where(c =>
            {
                if (c.Args.Count(a => a.Name == null) > m.Params.Count) return false;
                if (c.Args.Any(a => a.Name != null && !names.Contains(a.Name))) return false;
                if (!ambiguous) return true;
                var r = c.Receiver ?? "";
                if (r.Length == 0 || r == "this" || r == "base") return c.File.TypeAt(c.Index) == m.TypeName;
                return r.Split('.', '(', ')', '?').Contains(m.TypeName);
            }).ToList();
        }

        // ---------------------------------------------------------------- constants

        public CVal Const(string owner, string name)
        {
            var key = owner + "." + name;
            Consts.TryGetValue(key, out var decl);
            if (Reflected.TryGetValue(key, out var rv))
                return CVal.K(Norm(rv), TypeOfValue(rv), "const " + key, decl != null ? decl.File.Where(decl.Line) : "(reflection)");
            if (decl == null) return null;
            if (decl.Evaluating) return CVal.U(FirebaseType(decl.Type), "const " + key + " (cycle)");
            if (decl.Value == null)
            {
                decl.Evaluating = true;
                try { decl.Value = Eval(new EvalEnv(decl.File, null), decl.Start, decl.End); }
                finally { decl.Evaluating = false; }
            }
            var v = decl.Value;
            return v.Known ? CVal.K(v.Value, v.Type ?? FirebaseType(decl.Type), "const " + key, decl.File.Where(decl.Line))
                           : CVal.U(FirebaseType(decl.Type), "const " + key + " = " + v.How, decl.File.Where(decl.Line));
        }

        public static object Norm(object v)
        {
            switch (v)
            {
                case sbyte _: case byte _: case short _: case ushort _: case int _: case uint _: case long _: return Convert.ToInt64(v, CultureInfo.InvariantCulture);
                case ulong u: return (long)u;
                case float f: return (double)f;
                case char ch: return ch.ToString();
                default: return v;
            }
        }

        public static string TypeOfValue(object v)
        {
            switch (Norm(v))
            {
                case long _: return "long"; case double _: return "double"; case decimal _: return "double";
                case string _: return "string"; case bool _: return "bool"; case EnumVal e: return "enum:" + e.Type;
                default: return v?.GetType().IsEnum == true ? "enum:" + v.GetType().Name : null;
            }
        }

        /// The Firebase-side type of a declared C# type (KB section 11.2: integers → long, float/double → double).
        public string FirebaseType(string csType)
        {
            if (string.IsNullOrEmpty(csType)) return null;
            var t = csType.Trim().TrimEnd('?');
            switch (t)
            {
                case "int": case "long": case "short": case "byte": case "uint": case "ulong": case "sbyte": case "ushort":
                case "Int32": case "Int64": case "System.Int32": case "System.Int64": return "long";
                case "float": case "double": case "decimal": case "Single": case "Double": return "double";
                case "string": case "String": case "System.String": return "string";
                case "bool": case "Boolean": return "bool";
            }
            var simple = t.Split('.').Last();
            return Enums.ContainsKey(simple) ? "enum:" + simple : null;
        }

        // ---------------------------------------------------------------- expressions

        public CVal Eval(EvalEnv env, int s, int e)
        {
            if (e < s) return CVal.U(null, "empty");
            try
            {
                var p = new ExprParser(this, env, s, e);
                var v = p.Ternary();
                if (p.Pos <= e) return CVal.U(v.Type, "runtime: " + env.File.Text(s, e), env.File.Where(env.File[s].Line));
                return v;
            }
            catch (EvalStop)
            {
                return CVal.U(null, "runtime: " + env.File.Text(s, e), env.File.Where(env.File[s].Line));
            }
        }

        /// true / false / null (unknown) for an if condition.
        public bool? Truth(EvalEnv env, CsGuard g)
        {
            var v = Eval(env, g.Start, g.End);
            if (!v.Known || !(v.Value is bool b)) return null;
            return g.Negated ? !b : b;
        }

        /// A local variable at token index `at`: its declaration and the earlier assignments whose if guards hold.
        public CVal Local(EvalEnv env, string name, int at)
        {
            var f = env.File; var m = env.Method;
            if (m == null || m.BodyStart < 0 || env.Depth > 12) return null;
            var atGuards = f.Guards(at);
            CVal cur = null; string declType = null; bool found = false;
            for (int k = m.BodyStart; k < at && k <= m.BodyEnd; k++)
            {
                if (f[k].Kind != CsTokenKind.Ident || f[k].Text != name) continue;
                if (f.Is(k - 1, ".") || f.Is(k - 1, "?.")) continue;
                bool isDecl = f.Is(k + 1, "=") && IsTypeEnd(f, k - 1);
                bool isAssign = f.Is(k + 1, "=") && (f.Is(k - 1, ";") || f.Is(k - 1, "{") || f.Is(k - 1, "}") || f.Is(k - 1, ")") || f.Is(k - 1, "else") || k == m.BodyStart);
                bool isOut = f.Is(k - 1, "out") || f.Is(k - 2, "out") && IsTypeEnd(f, k - 1);
                bool isForeach = f.Is(k + 1, "in") && IsTypeEnd(f, k - 1);
                bool isCompound = f.Is(k + 1, "+=") || f.Is(k + 1, "-=") || f.Is(k + 1, "*=") || f.Is(k + 1, "/=") || f.Is(k + 1, "++") || f.Is(k + 1, "--") || f.Is(k - 1, "++") || f.Is(k - 1, "--") || f.Is(k + 1, "??=") || f.Is(k - 1, "ref");
                bool isTypedNoInit = !f.Is(k + 1, "=") && (f.Is(k + 1, ";")) && IsTypeEnd(f, k - 1);
                if (!(isDecl || isAssign || isOut || isForeach || isCompound || isTypedNoInit)) continue;
                if (isDecl || isOut || isForeach || isTypedNoInit) { found = true; declType = DeclType(f, k - 1); }
                if (!found && !isAssign && !isCompound) continue;
                if (!found && (isAssign || isCompound)) found = true;                         // a param reassigned, or a field: treated as local from here

                // does this definition reach `at`?
                bool conditional = false; bool skip = false;
                foreach (var g in f.Guards(k))
                {
                    var shared = atGuards.FirstOrDefault(x => x.Start == g.Start);
                    if (shared != null) { if (shared.Negated != g.Negated) { skip = true; break; } continue; }
                    var t = Truth(env.With(env.Depth + 1), g);
                    if (t == false) { skip = true; break; }
                    if (t == null) conditional = true;
                }
                if (skip) continue;
                CVal v;
                if (isOut || isForeach || isCompound) v = CVal.U(FirebaseType(declType), "runtime: " + name + " (" + (isOut ? "out" : isForeach ? "foreach" : "updated") + ")", f.Where(f[k].Line));
                else if (isTypedNoInit) v = CVal.U(FirebaseType(declType), "runtime: " + name + " (not initialised)", f.Where(f[k].Line));
                else
                {
                    int rs = k + 2, re = f.ExpressionEnd(rs, m.BodyEnd);
                    v = Eval(env.With(env.Depth + 1), rs, re);
                    if (v.Type == null) v.Type = FirebaseType(declType);
                }
                if (conditional && cur != null && !(cur.Known && v.Known && Equals(cur.Value, v.Value)))
                    cur = CVal.U(v.Type ?? cur.Type, "runtime: " + name + " depends on a condition", f.Where(f[k].Line));
                else if (conditional && cur == null) cur = CVal.U(v.Type, "runtime: " + name + " set only under a condition", f.Where(f[k].Line));
                else cur = v;
            }
            if (!found) return null;
            if (cur != null && cur.Type == null) cur.Type = FirebaseType(declType);
            return cur ?? CVal.U(FirebaseType(declType), "runtime: " + name);
        }

        static bool IsTypeEnd(CsFile f, int k) =>
            k >= 0 && ((f[k].Kind == CsTokenKind.Ident && !(f[k].Text == "return" || f[k].Text == "else" || f[k].Text == "new" || f[k].Text == "in" || f[k].Text == "is" || f[k].Text == "as" || f[k].Text == "case" || f[k].Text == "out" || f[k].Text == "ref" || f[k].Text == "await" || f[k].Text == "throw" || f[k].Text == "yield"))
                       || f.Is(k, ">") || f.Is(k, "]") || f.Is(k, "?"));

        static string DeclType(CsFile f, int end)
        {
            int k = end;
            if (f.Is(k, ">")) { int depth = 0; for (; k >= 0; k--) { if (f.Is(k, ">")) depth++; else if (f.Is(k, "<")) { depth--; if (depth == 0) { k--; break; } } } }
            else if (f.Is(k, "]")) k = f.Match(k) - 1;
            else if (f.Is(k, "?")) k--;
            return k >= 0 && k <= end ? f.Text(k, end) : null;
        }

        // ---------------------------------------------------------------- call paths

        /// The concrete ways the game reaches method m: each caller binds m's parameters (named, positional or
        /// default); a caller whose own parameters feed the call is traced further, up to MaxDepth.
        public List<CallPath> Paths(CsMethod m, int depth = MaxDepth, HashSet<string> visiting = null)
        {
            visiting = visiting ?? new HashSet<string>();
            var calls = CallsTo(m);
            if (calls.Count == 0 || depth <= 0 || visiting.Contains(m.Id))
            {
                var p = new CallPath { Note = calls.Count == 0 ? null : depth <= 0 ? "trace depth reached" : "recursive call" };
                foreach (var ps in m.Params) p.Env[ps.Name] = CVal.U(FirebaseType(ps.Type), "runtime: param " + ps.Name + (calls.Count == 0 ? " (no caller in the scanned code)" : ""));
                p.Chain.Add(m.Id); p.ChainIds.Add(m.Id);
                if (calls.Count > 0) p.Callers = calls.Select(c => (c.Method?.Id ?? c.File.TypeAt(c.Index)) + " (" + c.Where + ")").Distinct().ToList();
                return new List<CallPath> { p };
            }
            visiting = new HashSet<string>(visiting) { m.Id };
            var result = new List<CallPath>();
            foreach (var c in calls)
            {
                var cm = c.Method;
                List<CallPath> outer;
                if (cm != null && cm.Params.Count > 0 && FeedsCall(cm, c)) outer = Paths(cm, depth - 1, visiting);
                else
                {
                    var op = new CallPath();
                    if (cm != null) foreach (var ps in cm.Params) op.Env[ps.Name] = CVal.U(FirebaseType(ps.Type), "runtime: param " + ps.Name);
                    var id = cm?.Id ?? c.File.TypeAt(c.Index);
                    op.Chain.Add(id); op.ChainIds.Add(id);
                    if (cm != null) op.Callers = CallsTo(cm).Select(x => (x.Method?.Id ?? x.File.TypeAt(x.Index)) + " (" + x.Where + ")").Distinct().ToList();
                    outer = new List<CallPath> { op };
                }
                foreach (var op in outer)
                {
                    var callerEnv = new EvalEnv(c.File, cm, op.Env);
                    if (cm != null && c.File.Guards(c.Index).Any(g => Truth(callerEnv, g) == false)) continue;   // not reached on this path
                    var p = new CallPath { Note = op.Note, Callers = op.Callers };
                    var positional = c.Args.Where(a => a.Name == null).ToList();
                    for (int pi = 0; pi < m.Params.Count; pi++)
                    {
                        var ps = m.Params[pi];
                        var arg = c.Args.FirstOrDefault(a => a.Name == ps.Name) ?? (pi < positional.Count ? positional[pi] : null);
                        CVal v;
                        if (arg != null) v = Eval(callerEnv, arg.Start, arg.End);
                        else if (ps.DefaultStart >= 0)
                        {
                            var d = Eval(new EvalEnv(m.File, null), ps.DefaultStart, ps.DefaultEnd);
                            v = d.Known ? CVal.K(d.Value, d.Type, "default of " + ps.Name, c.Where) : CVal.U(d.Type, "default of " + ps.Name + ": " + d.How, c.Where);
                        }
                        else v = CVal.U(FirebaseType(ps.Type), "no argument for " + ps.Name, c.Where);
                        if (v.Type == null) v.Type = FirebaseType(ps.Type);
                        p.Env[ps.Name] = v;
                    }
                    p.Chain.AddRange(op.Chain.Take(op.Chain.Count - 1));
                    p.Chain.Add(op.Chain.Last() + " (" + c.Where + ")");
                    p.ChainIds.AddRange(op.ChainIds);
                    p.Chain.Add(m.Id); p.ChainIds.Add(m.Id);
                    result.Add(p);
                    if (result.Count >= MaxPaths) { p.Note = $"more than {MaxPaths} paths: the rest are not listed"; return result; }
                }
            }
            if (result.Count == 0)
            {
                var p = new CallPath { Note = "every caller's guard is false" };
                foreach (var ps in m.Params) p.Env[ps.Name] = CVal.U(FirebaseType(ps.Type), "runtime: param " + ps.Name);
                p.Chain.Add(m.Id); p.ChainIds.Add(m.Id); result.Add(p);
            }
            return result;
        }

        static bool FeedsCall(CsMethod cm, CsCall c)
        {
            var names = new HashSet<string>(cm.Params.Select(p => p.Name));
            int end = c.Args.Count > 0 ? c.Args.Max(a => a.End) : c.Index;
            for (int k = cm.BodyStart; k <= end && k <= cm.BodyEnd; k++)
                if (cm.File[k].Kind == CsTokenKind.Ident && names.Contains(cm.File[k].Text) && !cm.File.Is(k - 1, ".")) return true;
            return false;
        }
    }

    public sealed class ConstDecl
    {
        public CsFile File; public string Owner, Name, Type, Kind; public int Start, End, Line; public CVal Value; public bool Evaluating, Ambiguous;
        public string Where => File.Where(Line);
    }

    sealed class EvalStop : Exception { }

    /// Recursive descent over [s, e]: ?: || && == != < <= > >= + - * / % ! - casts, literals, names, a few calls.
    sealed class ExprParser
    {
        readonly CodeIndex m_ix; readonly EvalEnv m_env; readonly CsFile f; readonly int m_end;
        public int Pos;
        static readonly HashSet<string> s_castTypes = new HashSet<string> { "int", "long", "short", "byte", "uint", "ulong", "float", "double", "decimal", "string", "bool", "object" };

        public ExprParser(CodeIndex ix, EvalEnv env, int s, int e) { m_ix = ix; m_env = env; f = env.File; Pos = s; m_end = e; }

        bool At(string t) => Pos <= m_end && f.Is(Pos, t);
        CsToken Tok => Pos <= m_end ? f[Pos] : null;
        string Where => f.Where(f[Math.Min(Pos, m_end)].Line);

        public CVal Ternary()
        {
            var c = Coalesce();
            if (!At("?")) return c;
            Pos++; var a = Ternary();
            if (!At(":")) throw new EvalStop();
            Pos++; var b = Ternary();
            if (c.Known && c.Value is bool cb) return cb ? a : b;
            if (a.Known && b.Known && Equals(a.Value, b.Value)) return a;
            var type = a.Type == b.Type ? a.Type : a.Type ?? b.Type;
            return CVal.U(type, "runtime: " + a.Show + " or " + b.Show + " (condition known only at runtime)", Where);
        }

        CVal Coalesce()
        {
            var a = Or();
            while (At("??")) { Pos++; var b = Or(); a = a.Known && a.Value != null ? a : CVal.U(a.Type ?? b.Type, "runtime: ??"); }
            return a;
        }

        CVal Or()
        {
            var a = And();
            while (At("||"))
            {
                Pos++; var b = And();
                if (a.Known && a.Value is bool x && x) continue;
                if (b.Known && b.Value is bool y && y) { a = b; continue; }
                a = a.Known && b.Known ? CVal.K((bool)a.Value || (bool)b.Value, "bool", "expr", Where) : CVal.U("bool", "runtime: ||");
            }
            return a;
        }

        CVal And()
        {
            var a = Eq();
            while (At("&&"))
            {
                Pos++; var b = Eq();
                if (a.Known && a.Value is bool x && !x) continue;
                if (b.Known && b.Value is bool y && !y) { a = b; continue; }
                a = a.Known && b.Known ? CVal.K((bool)a.Value && (bool)b.Value, "bool", "expr", Where) : CVal.U("bool", "runtime: &&");
            }
            return a;
        }

        CVal Eq()
        {
            var a = Rel();
            while (At("==") || At("!="))
            {
                bool eq = At("=="); Pos++; var b = Rel();
                if (!a.Known || !b.Known) { a = CVal.U("bool", "runtime: comparison"); continue; }
                bool same = Equals(a.Value, b.Value) || (IsNum(a.Value) && IsNum(b.Value) && Math.Abs(D(a.Value) - D(b.Value)) < 1e-9)
                            || (a.Value is string sa && b.Value is string sb && sa == sb);
                a = CVal.K(eq ? same : !same, "bool", "expr", Where);
            }
            return a;
        }

        CVal Rel()
        {
            var a = Add();
            while (At("<") || At("<=") || At(">") || At(">=") || At("is") || At("as"))
            {
                if (At("is") || At("as")) throw new EvalStop();
                var op = Tok.Text; Pos++; var b = Add();
                if (!a.Known || !b.Known || !IsNum(a.Value) || !IsNum(b.Value)) { a = CVal.U("bool", "runtime: comparison"); continue; }
                double x = D(a.Value), y = D(b.Value);
                bool r = op == "<" ? x < y : op == "<=" ? x <= y : op == ">" ? x > y : x >= y;
                a = CVal.K(r, "bool", "expr", Where);
            }
            return a;
        }

        CVal Add()
        {
            var a = Mul();
            while (At("+") || At("-"))
            {
                bool plus = At("+"); Pos++; var b = Mul();
                if (plus && (a.Type == "string" || b.Type == "string" || a.Value is string || b.Value is string))
                    a = a.Known && b.Known ? CVal.K(CVal.Fmt(a.Value) + CVal.Fmt(b.Value), "string", "expr", Where) : CVal.U("string", "runtime: text built at runtime");
                else if (a.Known && b.Known && IsNum(a.Value) && IsNum(b.Value))
                    a = Num(plus ? D(a.Value) + D(b.Value) : D(a.Value) - D(b.Value), a.Value is double || b.Value is double);
                else a = CVal.U(a.Type == "double" || b.Type == "double" ? "double" : a.Type == "long" && b.Type == "long" ? "long" : a.Type ?? b.Type, "runtime: arithmetic");
            }
            return a;
        }

        CVal Mul()
        {
            var a = Unary();
            while (At("*") || At("/") || At("%"))
            {
                var op = Tok.Text; Pos++; var b = Unary();
                if (a.Known && b.Known && IsNum(a.Value) && IsNum(b.Value))
                {
                    bool dbl = a.Value is double || b.Value is double;
                    double x = D(a.Value), y = D(b.Value);
                    if (op != "*" && y == 0) { a = CVal.U(dbl ? "double" : "long", "runtime: division by zero"); continue; }
                    a = Num(op == "*" ? x * y : op == "/" ? (dbl ? x / y : Math.Truncate(x / y)) : x % y, dbl);
                }
                else a = CVal.U(a.Type == "double" || b.Type == "double" ? "double" : a.Type ?? b.Type, "runtime: arithmetic");
            }
            return a;
        }

        CVal Unary()
        {
            if (At("!")) { Pos++; var v = Unary(); return v.Known && v.Value is bool b ? CVal.K(!b, "bool", v.How, v.Where) : CVal.U("bool", "runtime: !"); }
            if (At("-")) { Pos++; var v = Unary(); return v.Known && IsNum(v.Value) ? Num(-D(v.Value), v.Value is double, v.How, v.Where) : CVal.U(v.Type, "runtime: -"); }
            if (At("+")) { Pos++; return Unary(); }
            if (At("++") || At("--") || At("await") || At("ref") || At("out")) throw new EvalStop();
            // cast: ( type ) operand
            if (At("(") && Pos + 2 <= m_end && f[Pos + 1].Kind == CsTokenKind.Ident && s_castTypes.Contains(f[Pos + 1].Text) && f.Is(Pos + 2, ")") && Pos + 3 <= m_end && !IsBinaryOp(Pos + 3))
            {
                var type = f[Pos + 1].Text; Pos += 3;
                var v = Unary();
                var ft = m_ix.FirebaseType(type);
                if (!v.Known) return CVal.U(ft, v.How, v.Where);
                if (ft == "long" && IsNum(v.Value)) return CVal.K((long)Math.Truncate(D(v.Value)), "long", v.How, v.Where);
                if (ft == "double" && IsNum(v.Value)) return CVal.K(D(v.Value), "double", v.How, v.Where);
                return v;
            }
            return Postfix();
        }

        bool IsBinaryOp(int k) => f.Is(k, "+") || f.Is(k, "-") || f.Is(k, "*") || f.Is(k, "/") || f.Is(k, "==") || f.Is(k, "&&") || f.Is(k, "||") || f.Is(k, "?") || f.Is(k, ")") || f.Is(k, ";") || f.Is(k, ",");

        CVal Postfix()
        {
            var t = Tok ?? throw new EvalStop();
            string where = f.Where(t.Line);
            switch (t.Kind)
            {
                case CsTokenKind.String: Pos++; return Member(CVal.K(t.Value, "string", "literal", where));
                case CsTokenKind.Char: Pos++; return CVal.K(t.Value, "string", "literal", where);
                case CsTokenKind.Number: Pos++; return Member(ParseNumber(t.Text, where));
                case CsTokenKind.Interpolated: Pos++; return Member(Interpolate(t, where));
            }
            if (At("("))
            {
                int close = f.Match(Pos); if (close > m_end) throw new EvalStop();
                var inner = m_ix.Eval(m_env, Pos + 1, close - 1);
                Pos = close + 1;
                return Member(inner);
            }
            if (At("new") || At("typeof") || At("default") || At("delegate") || At("stackalloc") || At("checked") || At("unchecked")) throw new EvalStop();
            if (At("nameof") && f.Is(Pos + 1, "("))
            {
                int close = f.Match(Pos + 1); var last = f[close - 1].Text; Pos = close + 1;
                return CVal.K(last, "string", "nameof", where);
            }
            if (t.Kind != CsTokenKind.Ident) throw new EvalStop();
            if (t.Text == "true" || t.Text == "false") { Pos++; return CVal.K(t.Text == "true", "bool", "literal", where); }
            if (t.Text == "null") { Pos++; return CVal.K(null, null, "literal", where); }

            // a name chain: a.b.c, with calls and member reads
            var head = t.Text; int headIndex = Pos; Pos++;
            if (At("=>")) throw new EvalStop();                                       // lambda
            CVal cur = null; var path = new List<string> { head };
            if (!At("(") && !At("<"))
            {
                // a local (declared or assigned earlier in the method), a parameter of this path, a constant of the
                // enclosing type, or the level under test; otherwise the start of a qualified name
                if (m_env.Level != null && m_ix.LevelNames.Contains(head) && !At(".")) cur = CVal.K((long)m_env.Level.Value, "long", "level under test", where);
                if (cur == null) cur = m_ix.Local(m_env, head, headIndex);
                if (cur == null && m_env.Params.TryGetValue(head, out var pv)) cur = pv;
                if (cur == null) cur = m_ix.Const(f.TypeAt(headIndex), head);
                if (cur != null) path = null;
            }
            while (true)
            {
                    if (At("(") || (At("<") && GenericCall()))
                {
                    if (At("<")) Pos = GenericEnd();
                    int close = f.Match(Pos); if (close > m_end) throw new EvalStop();
                    var args = f.SplitTop(Pos + 1, close - 1).Where(a => a.e >= a.s).ToList();
                    Pos = close + 1;
                    cur = Call(path, cur, args, where);
                    path = null;
                    continue;
                }
                if (At(".") || At("?."))
                {
                    Pos++;
                    var name = Tok?.Text ?? throw new EvalStop(); Pos++;
                    if (path != null)
                    {
                        var owner = path.Last();
                        var c = At("(") ? null : m_ix.Const(owner, name);
                        if (c != null) { cur = c; path = null; continue; }
                        if (!At("(") && m_ix.Enums.TryGetValue(owner, out var members) && members.Contains(name)) { cur = CVal.K(new EnumVal { Type = owner, Member = name }, "enum:" + owner, "enum " + owner + "." + name, where); path = null; continue; }
                        if (!At("(") && !At(".") && m_env.Level != null && m_ix.LevelNames.Contains(name)) { cur = CVal.K((long)m_env.Level.Value, "long", "level under test", where); path = null; continue; }
                        path.Add(name); continue;
                    }
                    if (At("(")) { path = new List<string> { "\0value", name }; continue; }   // method on a value: handled in Call
                    cur = MemberOf(cur, name, where); continue;
                }
                if (At("[")) { Pos = f.Match(Pos) + 1; cur = CVal.U(null, "runtime: indexer"); path = null; continue; }
                if (At("++") || At("--")) throw new EvalStop();
                break;
            }
            if (path != null)
            {
                var text = string.Join(".", path);
                if (m_env.Level != null && m_ix.LevelNames.Contains(path.Last())) return CVal.K((long)m_env.Level.Value, "long", "level under test", where);
                return CVal.U(null, "runtime: " + text, where);
            }
            return cur;
        }

        bool GenericCall() { int k = GenericEnd(); return k > 0 && k <= m_end && f.Is(k, "("); }
        int GenericEnd()
        {
            int k = Pos + 1, depth = 1;
            while (k <= m_end && depth > 0 && (f[k].Kind == CsTokenKind.Ident || f.Is(k, ".") || f.Is(k, ",") || f.Is(k, "<") || f.Is(k, ">") || f.Is(k, "[") || f.Is(k, "]") || f.Is(k, "?")))
            { if (f.Is(k, "<")) depth++; else if (f.Is(k, ">")) depth--; k++; }
            return depth == 0 ? k : -1;
        }

        CVal Member(CVal v)
        {
            while (At(".") && Pos + 1 <= m_end)
            {
                var name = f[Pos + 1].Text;
                if (f.Is(Pos + 2, "("))
                {
                    int close = f.Match(Pos + 2);
                    var args = f.SplitTop(Pos + 3, close - 1).Where(a => a.e >= a.s).ToList();
                    Pos = close + 1;
                    v = Call(new List<string> { "\0value", name }, v, args, v.Where);
                }
                else { Pos += 2; v = MemberOf(v, name, v.Where); }
            }
            return v;
        }

        CVal MemberOf(CVal v, string name, string where)
        {
            if (name == "Length" || name == "Count")
                return v != null && v.Known && v.Value is string s ? CVal.K((long)s.Length, "long", v.How, v.Where) : CVal.U("long", "runtime: ." + name);
            if (m_env.Level != null && m_ix.LevelNames.Contains(name)) return CVal.K((long)m_env.Level.Value, "long", "level under test", where);
            return CVal.U(null, "runtime: ." + name, where);
        }

        CVal Call(List<string> path, CVal target, List<(int s, int e)> args, string where)
        {
            var name = path != null ? path.Last() : null;
            var owner = path != null && path.Count >= 2 ? path[path.Count - 2] : null;
            CVal Arg(int i) => i < args.Count ? m_ix.Eval(m_env, args[i].s, args[i].e) : CVal.U(null, "missing argument");
            if (owner == "\0value")
            {
                switch (name)
                {
                    case "ToString" when args.Count == 0:
                        return target != null && target.Known ? CVal.K(CVal.Fmt(target.Value), "string", target.How, target.Where) : CVal.U("string", (target?.How ?? "runtime: value") + ".ToString()", where);
                    case "ToLower": case "ToLowerInvariant":
                        return target != null && target.Known && target.Value is string s ? CVal.K(s.ToLowerInvariant(), "string", target.How, target.Where) : CVal.U("string", "runtime: ToLower");
                    case "ToUpper": case "ToUpperInvariant":
                        return target != null && target.Known && target.Value is string u ? CVal.K(u.ToUpperInvariant(), "string", target.How, target.Where) : CVal.U("string", "runtime: ToUpper");
                    case "Trim":
                        return target != null && target.Known && target.Value is string tr ? CVal.K(tr.Trim(), "string", target.How, target.Where) : CVal.U("string", "runtime: Trim");
                    case "Equals" when args.Count == 1:
                    {
                        var o = Arg(0);
                        return target != null && target.Known && o.Known ? CVal.K(Equals(CVal.Fmt(target.Value), CVal.Fmt(o.Value)), "bool", "expr", where) : CVal.U("bool", "runtime: Equals");
                    }
                }
                return CVal.U(null, "runtime: ." + name + "(…)", where);
            }
            if (owner == "string" || owner == "String")
            {
                if (name == "IsNullOrEmpty" && args.Count == 1) { var a = Arg(0); return a.Known ? CVal.K(string.IsNullOrEmpty(a.Value as string), "bool", "expr", where) : CVal.U("bool", "runtime: IsNullOrEmpty"); }
                if (name == "Format" && args.Count >= 1)
                {
                    var fmt = Arg(0); var rest = Enumerable.Range(1, args.Count - 1).Select(Arg).ToList();
                    if (fmt.Known && fmt.Value is string fs && rest.All(r => r.Known))
                        return CVal.K(string.Format(CultureInfo.InvariantCulture, fs, rest.Select(r => (object)CVal.Fmt(r.Value)).ToArray()), "string", "string.Format", where);
                    return new CVal { Known = false, Type = "string", How = "runtime: string.Format(" + (fmt.Known ? "\"" + fmt.Value + "\"" : "…") + ", …)", Where = where, Pattern = fmt.Known ? fmt.Value as string : null };
                }
                if (name == "Concat") { var parts = args.Select((_, i) => Arg(i)).ToList(); return parts.All(p => p.Known) ? CVal.K(string.Concat(parts.Select(p => CVal.Fmt(p.Value))), "string", "string.Concat", where) : CVal.U("string", "runtime: Concat"); }
            }
            return CVal.U(null, "runtime: " + (path != null ? string.Join(".", path) : "call") + "(…)", where);
        }

        CVal Interpolate(CsToken t, string where)
        {
            var sb = new System.Text.StringBuilder(); bool known = true; string how = "interpolated";
            foreach (var (hole, text) in t.Parts)
            {
                if (!hole) { sb.Append(text); continue; }
                if (TopColon(text) >= 0) { known = false; continue; }                   // format or alignment
                // a hole is evaluated in the enclosing type's context (constants, level under test), without locals
                CsFile sub;
                try { sub = CsFile.Parse(f.Path, text, new HashSet<string>()); } catch (CsParseException) { known = false; continue; }
                if (sub.Count == 0) { known = false; continue; }
                foreach (var x in sub.Tokens) x.Line = t.Line;
                sub.Types.Add(new CsTypeDecl { Name = f.TypeAt(Pos - 1), Kind = "class", BodyStart = -1, BodyEnd = int.MaxValue });
                var v = m_ix.Eval(new EvalEnv(sub, null) { Level = m_env.Level }, 0, sub.Count - 1);
                if (!v.Known) { known = false; continue; }
                sb.Append(CVal.Fmt(v.Value));
                if (v.How.StartsWith("const")) how = "interpolated with " + v.How;
            }
            return known ? CVal.K(sb.ToString(), "string", how, where) : CVal.U("string", "runtime: interpolated string", where);
        }

        static int TopColon(string s)
        {
            int depth = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '(' || c == '[') depth++; else if (c == ')' || c == ']') depth--;
                else if (c == '?' ) return -1;                                           // a ternary: evaluated as a whole
                else if ((c == ':' || c == ',') && depth == 0) return i;                // format or alignment
            }
            return -1;
        }

        static bool IsNum(object v) => v is long || v is double;
        static double D(object v) => Convert.ToDouble(v, CultureInfo.InvariantCulture);
        CVal Num(double d, bool dbl, string how = "expr", string where = null) => dbl ? CVal.K(d, "double", how, where ?? Where) : CVal.K((long)d, "long", how, where ?? Where);

        static CVal ParseNumber(string text, string where)
        {
            var t = text.Replace("_", "");
            bool dbl = t.Contains(".") || t.EndsWith("f", StringComparison.OrdinalIgnoreCase) || t.EndsWith("d", StringComparison.OrdinalIgnoreCase) || t.EndsWith("m", StringComparison.OrdinalIgnoreCase)
                       || (!t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && (t.Contains("e") || t.Contains("E")));
            var core = t.TrimEnd('f', 'F', 'd', 'D', 'm', 'M', 'l', 'L', 'u', 'U');
            if (core.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return CVal.K(Convert.ToInt64(core.Substring(2), 16), "long", "literal", where);
            if (core.StartsWith("0b", StringComparison.OrdinalIgnoreCase)) return CVal.K(Convert.ToInt64(core.Substring(2), 2), "long", "literal", where);
            if (dbl) return CVal.K(double.Parse(core, NumberStyles.Float, CultureInfo.InvariantCulture), "double", "literal", where);
            return CVal.K(long.Parse(core, NumberStyles.Integer, CultureInfo.InvariantCulture), "long", "literal", where);
        }
    }
}
#endif
