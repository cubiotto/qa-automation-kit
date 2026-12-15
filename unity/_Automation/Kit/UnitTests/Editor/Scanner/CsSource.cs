#if QA_AUTOMATION
using System.Collections.Generic;
using System.Linq;

namespace QA.Automation.UnitTests.Scanner
{
    public sealed class CsParam { public string Type, Name; public int DefaultStart = -1, DefaultEnd = -1; }
    public sealed class CsArg { public string Name; public int Start, End; }          // token range, inclusive
    public sealed class CsGuard { public int Start, End; public bool Negated; }       // an if condition (inclusive range)

    public sealed class CsMethod
    {
        public CsFile File; public string TypeName, Name; public List<CsParam> Params = new List<CsParam>();
        public int NameIndex, BodyStart, BodyEnd, Line; public bool Block;          // body range inclusive, -1 when none; Block = { } body
        public string Id => TypeName + "." + Name;
        public override string ToString() => Id;
    }

    public sealed class CsCall
    {
        public CsFile File; public string Name, Receiver; public List<CsArg> Args = new List<CsArg>();
        public int Index, Line; public CsMethod Method;                              // Index = the name token
        public string Where => File.Where(Line);
    }

    public sealed class CsTypeDecl { public string Name, Kind; public int BodyStart, BodyEnd; public List<string> EnumMembers; }

    /// The structure the scanner needs over one file's tokens: bracket pairs, types, methods (block and => bodies),
    /// invocations with positional and named arguments, and the if/else guards around any token.
    public sealed class CsFile
    {
        public string Path; public List<CsToken> Tokens;
        public List<CsTypeDecl> Types = new List<CsTypeDecl>();
        public List<CsMethod> Methods = new List<CsMethod>();
        public List<CsCall> Calls = new List<CsCall>();
        int[] m_match;
        readonly List<(int condStart, int condEnd, int thenStart, int thenEnd, int elseStart, int elseEnd)> m_ifs = new List<(int, int, int, int, int, int)>();
        readonly HashSet<int> m_declNames = new HashSet<int>();

        static readonly HashSet<string> s_notNames = new HashSet<string> {
            "if", "for", "foreach", "while", "switch", "catch", "using", "lock", "fixed", "nameof", "typeof", "sizeof",
            "default", "checked", "unchecked", "return", "new", "throw", "when", "base", "this", "stackalloc", "await", "is", "as", "in", "out", "ref" };
        static readonly HashSet<string> s_notBeforeDecl = new HashSet<string> {
            "return", "new", "await", "throw", "else", "case", "in", "is", "as", "yield", "typeof", "nameof", "sizeof", "default", "when", "goto" };

        public CsToken this[int i] => Tokens[i];
        public int Count => Tokens.Count;
        public string Where(int line) => Path + ":" + line;
        public int Match(int i) => m_match[i];
        public bool Is(int i, string text) => i >= 0 && i < Tokens.Count && Tokens[i].Text == text && Tokens[i].Kind != CsTokenKind.String && Tokens[i].Kind != CsTokenKind.Char;
        public string Text(int s, int e) => string.Join(" ", Tokens.Skip(s).Take(e - s + 1).Select(t => t.Kind == CsTokenKind.String ? "\"" + t.Value + "\"" : t.Kind == CsTokenKind.Interpolated ? t.Text : t.Text))
            .Replace(" . ", ".").Replace(" (", "(").Replace("( ", "(").Replace(" )", ")").Replace(" ,", ",").Replace(" ;", ";").Replace(" [", "[").Replace("[ ", "[").Replace(" ]", "]").Replace("! ", "!").Replace(" ?.", "?.").Replace("?. ", "?.");

        public static CsFile Parse(string path, string text, ISet<string> defines)
        {
            var f = new CsFile { Path = path, Tokens = CsLexer.Tokenize(text, path, defines) };
            f.Brackets(); f.FindTypes(); f.FindMethods(); f.FindCalls();
            foreach (var m in f.Methods) if (m.Block) f.WalkBlock(m.BodyStart, m.BodyEnd);
            return f;
        }

        void Brackets()
        {
            m_match = Enumerable.Repeat(-1, Tokens.Count).ToArray();
            var st = new Stack<int>();
            for (int i = 0; i < Tokens.Count; i++)
            {
                var t = Tokens[i]; if (t.Kind != CsTokenKind.Punct) continue;
                if (t.Text == "(" || t.Text == "[" || t.Text == "{") st.Push(i);
                else if (t.Text == ")" || t.Text == "]" || t.Text == "}")
                {
                    if (st.Count == 0) throw new CsParseException(Path, t.Line, $"unmatched '{t.Text}'");
                    int o = st.Pop(); var want = t.Text == ")" ? "(" : t.Text == "]" ? "[" : "{";
                    if (Tokens[o].Text != want) throw new CsParseException(Path, t.Line, $"'{t.Text}' closes '{Tokens[o].Text}' from line {Tokens[o].Line}");
                    m_match[o] = i; m_match[i] = o;
                }
            }
            if (st.Count > 0) throw new CsParseException(Path, Tokens[st.Peek()].Line, $"'{Tokens[st.Peek()].Text}' never closed");
        }

        void FindTypes()
        {
            for (int i = 0; i + 1 < Tokens.Count; i++)
            {
                var k = Tokens[i].Text;
                if (Tokens[i].Kind != CsTokenKind.Ident || !(k == "class" || k == "struct" || k == "interface" || k == "enum" || k == "record")) continue;
                if (Tokens[i + 1].Kind != CsTokenKind.Ident) continue;
                if (i > 0 && (Is(i - 1, ".") || Is(i - 1, "<") || Is(i - 1, ","))) continue;   // where T : class
                int b = i + 2; while (b < Tokens.Count && !Is(b, "{") && !Is(b, ";")) b++;
                if (b >= Tokens.Count || !Is(b, "{")) continue;
                var d = new CsTypeDecl { Name = Tokens[i + 1].Text, Kind = k, BodyStart = b, BodyEnd = Match(b) };
                if (k == "enum")
                {
                    d.EnumMembers = new List<string>();
                    for (int j = b + 1; j < d.BodyEnd; j++)
                        if (Tokens[j].Kind == CsTokenKind.Ident && (Is(j - 1, "{") || Is(j - 1, ","))) d.EnumMembers.Add(Tokens[j].Text);
                }
                Types.Add(d);
            }
        }

        public string TypeAt(int i)
        {
            CsTypeDecl best = null;
            foreach (var d in Types) if (d.Kind != "enum" && d.BodyStart < i && i < d.BodyEnd && (best == null || d.BodyStart > best.BodyStart)) best = d;
            return best?.Name ?? "";
        }

        void FindMethods()
        {
            for (int i = 1; i + 1 < Tokens.Count; i++)
            {
                var t = Tokens[i];
                if (t.Kind != CsTokenKind.Ident || !Is(i + 1, "(") || s_notNames.Contains(t.Text)) continue;
                var prev = Tokens[i - 1];
                bool typeBefore = (prev.Kind == CsTokenKind.Ident && !s_notBeforeDecl.Contains(prev.Text)) || Is(i - 1, ">") || Is(i - 1, "]") || Is(i - 1, "?");
                if (!typeBefore) continue;
                if (Is(i - 2, ".") && prev.Kind == CsTokenKind.Ident) continue;             // a.b(…) is a call
                int close = Match(i + 1), after = close + 1;
                if (after >= Tokens.Count) continue;
                if (Is(after, ":") || Is(after, "where"))                                  // ctor initializer, generic constraint
                {
                    while (after < Tokens.Count && !Is(after, "{") && !Is(after, "=>") && !Is(after, ";"))
                        after = Is(after, "(") ? Match(after) + 1 : after + 1;
                }
                if (!(Is(after, "{") || Is(after, "=>") || Is(after, ";"))) continue;
                if (Is(after, ";") && !(prev.Kind == CsTokenKind.Ident || Is(i - 1, ">"))) continue;
                // "x = Foo(a);" is a call; a declaration's "(" follows a type, and a statement never ends ") ;" after one
                if (Is(after, ";") && IsCallContext(i)) continue;
                var m = new CsMethod { File = this, TypeName = TypeAt(i), Name = t.Text, NameIndex = i, Line = t.Line, BodyStart = -1, BodyEnd = -1 };
                m.Params = ReadParams(i + 1, close);
                if (Is(after, "{")) { m.BodyStart = after + 1; m.BodyEnd = Match(after) - 1; m.Block = true; }
                else if (Is(after, "=>")) { int e = after + 1; while (e < Tokens.Count && !Is(e, ";")) e = IsOpen(e) ? Match(e) + 1 : e + 1; m.BodyStart = after + 1; m.BodyEnd = e - 1; }
                Methods.Add(m); m_declNames.Add(i);
            }
        }

        bool IsCallContext(int nameIndex)
        {
            // walk back over the "type" tokens; a declaration starts after ; { } or an attribute / modifier
            int k = nameIndex - 1;
            while (k >= 0 && (Tokens[k].Kind == CsTokenKind.Ident || Is(k, ".") || Is(k, "<") || Is(k, ">") || Is(k, ",") || Is(k, "?") || Is(k, "[") || Is(k, "]"))) k--;
            return k >= 0 && !(Is(k, ";") || Is(k, "{") || Is(k, "}") || Is(k, ")"));
        }

        bool IsOpen(int i) => Is(i, "(") || Is(i, "[") || Is(i, "{");

        List<CsParam> ReadParams(int open, int close)
        {
            var ps = new List<CsParam>();
            foreach (var (s, e) in SplitTop(open + 1, close - 1))
            {
                int a = s;
                while (a <= e && Is(a, "[")) a = Match(a) + 1;                                 // attributes
                while (a <= e && (Is(a, "ref") || Is(a, "out") || Is(a, "in") || Is(a, "params") || Is(a, "this"))) a++;
                int eq = -1; for (int k = a; k <= e; k++) { if (IsOpen(k)) { k = Match(k); continue; } if (Is(k, "=")) { eq = k; break; } }
                int nameAt = (eq >= 0 ? eq : e + 1) - 1;
                if (nameAt < a || Tokens[nameAt].Kind != CsTokenKind.Ident) continue;
                ps.Add(new CsParam { Name = Tokens[nameAt].Text, Type = Text(a, nameAt - 1), DefaultStart = eq >= 0 ? eq + 1 : -1, DefaultEnd = eq >= 0 ? e : -1 });
            }
            return ps;
        }

        /// Comma-separated pieces of [s, e] at bracket depth 0 (inclusive ranges); nothing for an empty range.
        public List<(int s, int e)> SplitTop(int s, int e)
        {
            var r = new List<(int, int)>(); if (e < s) return r;
            int start = s;
            for (int k = s; k <= e; k++)
            {
                if (IsOpen(k)) { k = Match(k); continue; }
                if (Is(k, "<")) { int g = GenericClose(k, e); if (g > 0) { k = g; continue; } }
                if (Is(k, ",")) { r.Add((start, k - 1)); start = k + 1; }
            }
            r.Add((start, e));
            return r;
        }

        /// The '>' closing a generic argument list opened at k (Dictionary<string, object>), or -1 when '<' is a
        /// less-than operator.
        public int GenericClose(int k, int limit)
        {
            if (k == 0 || Tokens[k - 1].Kind != CsTokenKind.Ident) return -1;
            int depth = 1;
            for (int j = k + 1; j <= limit; j++)
            {
                if (Is(j, "<")) depth++;
                else if (Is(j, ">")) { if (--depth == 0) return j; }
                else if (!(Tokens[j].Kind == CsTokenKind.Ident || Is(j, ".") || Is(j, ",") || Is(j, "[") || Is(j, "]") || Is(j, "?"))) return -1;
            }
            return -1;
        }

        void FindCalls()
        {
            for (int i = 0; i + 1 < Tokens.Count; i++)
            {
                var t = Tokens[i];
                if (t.Kind != CsTokenKind.Ident || s_notNames.Contains(t.Text) || m_declNames.Contains(i)) continue;
                int open = i + 1;
                if (Is(open, "<"))                                                        // Foo<T>(…)
                {
                    int k = open + 1, depth = 1;
                    while (k < Tokens.Count && depth > 0 && (Tokens[k].Kind == CsTokenKind.Ident || Is(k, ".") || Is(k, ",") || Is(k, "<") || Is(k, ">") || Is(k, "[") || Is(k, "]") || Is(k, "?")))
                    { if (Is(k, "<")) depth++; else if (Is(k, ">")) depth--; k++; }
                    if (depth != 0 || !Is(k, "(")) continue;
                    open = k;
                }
                if (!Is(open, "(")) continue;
                if (i > 0 && Is(i - 1, "new")) continue;                                  // object creation
                var c = new CsCall { File = this, Name = t.Text, Index = i, Line = t.Line, Receiver = Receiver(i), Method = MethodAt(i) };
                foreach (var (s, e) in SplitTop(open + 1, Match(open) - 1))
                {
                    if (e < s) continue;
                    if (s + 1 <= e && Tokens[s].Kind == CsTokenKind.Ident && Is(s + 1, ":")) c.Args.Add(new CsArg { Name = Tokens[s].Text, Start = s + 2, End = e });
                    else c.Args.Add(new CsArg { Start = s, End = e });
                }
                Calls.Add(c);
            }
        }

        string Receiver(int nameIndex)
        {
            int k = nameIndex - 1; int end = k;
            if (!(Is(k, ".") || Is(k, "?."))) return "";
            while (k >= 0)
            {
                if (Is(k, ".") || Is(k, "?.")) { k--; continue; }
                if (Is(k, ")") || Is(k, "]")) { k = Match(k) - 1; continue; }
                if (Tokens[k].Kind == CsTokenKind.Ident) { if (k > 0 && (Is(k - 1, ".") || Is(k - 1, "?."))) { k--; continue; } break; }
                k++; break;
            }
            if (k < 0) k = 0;
            return Text(k, end - 1);
        }

        public CsMethod MethodAt(int i)
        {
            CsMethod best = null;
            foreach (var m in Methods) if (m.BodyStart >= 0 && m.BodyStart <= i && i <= m.BodyEnd && (best == null || m.BodyStart > best.BodyStart)) best = m;
            return best;
        }

        // ---- statements and if/else guards

        /// Index of the last token of the statement that starts at k.
        public int StatementEnd(int k)
        {
            if (k >= Tokens.Count) throw new CsParseException(Path, Tokens[Tokens.Count - 1].Line, "statement runs past the end of the file");
            if (Is(k, "{")) return Match(k);
            if (Is(k, "if") && Is(k + 1, "("))
            {
                int end = StatementEnd(Match(k + 1) + 1);
                if (Is(end + 1, "else")) end = StatementEnd(end + 2);
                return end;
            }
            if ((Is(k, "for") || Is(k, "foreach") || Is(k, "while") || Is(k, "using") || Is(k, "lock") || Is(k, "fixed")) && Is(k + 1, "("))
                return StatementEnd(Match(k + 1) + 1);
            if (Is(k, "do")) { int b = StatementEnd(k + 1); int w = b + 1; if (!Is(w, "while")) throw new CsParseException(Path, Tokens[k].Line, "do without while"); return Match(w + 1) + 1; }
            if (Is(k, "switch") && Is(k + 1, "(")) { int b = Match(k + 1) + 1; return Is(b, "{") ? Match(b) : StatementEnd(b); }
            if (Is(k, "try"))
            {
                int end = Match(k + 1);
                while (Is(end + 1, "catch") || Is(end + 1, "finally"))
                {
                    int b = end + 2; if (Is(b, "(")) b = Match(b) + 1;
                    if (Is(b, "when")) b = Match(b + 1) + 1;
                    end = Match(b);
                }
                return end;
            }
            if ((Is(k, "case") || Is(k, "default")) && !Is(k + 1, "("))
            {
                int c = k; while (c < Tokens.Count && !Is(c, ":")) c = IsOpen(c) ? Match(c) + 1 : c + 1;
                return c;                                                                     // the label alone
            }
            for (int j = k; j < Tokens.Count; j++)
            {
                if (Is(j, ";")) return j;
                if (Is(j, "{"))
                {
                    // a block that ends the statement: a local function or a property body; an initializer doesn't
                    if (j > 0 && Is(j - 1, ")") && m_declNames.Contains(Match(j - 1) - 1)) return Match(j);
                    if (j > 0 && (Tokens[j - 1].Kind == CsTokenKind.Ident && !Is(j - 1, "new") && !IsInitializerOwner(j))) return Match(j);
                    j = Match(j); continue;
                }
                if (IsOpen(j)) { j = Match(j); continue; }
                if (Is(j, "}")) throw new CsParseException(Path, Tokens[k].Line, "statement without ';'");
            }
            throw new CsParseException(Path, Tokens[k].Line, "statement without ';'");
        }

        bool IsInitializerOwner(int brace)
        {
            // "new Foo {", "new Foo<T> {", "= {" (array) are initializers; "get {" / "set {" / "Name {" are blocks
            for (int k = brace - 1; k >= 0 && k > brace - 12; k--)
            {
                if (Is(k, "new")) return true;
                if (Is(k, ";") || Is(k, "{") || Is(k, "}") || Is(k, "=") || Is(k, "(")) return false;
            }
            return false;
        }

        void WalkBlock(int s, int e)
        {
            int k = s;
            while (k <= e)
            {
                int end = StatementEnd(k);
                if (end > e) throw new CsParseException(Path, Tokens[k].Line, "statement crosses the end of its block");
                WalkStatement(k, end);
                k = end + 1;
            }
        }

        void WalkStatement(int k, int end)
        {
            if (Is(k, "{")) { WalkBlock(k + 1, Match(k) - 1); return; }
            if (Is(k, "if") && Is(k + 1, "("))
            {
                int condOpen = k + 1, condClose = Match(condOpen);
                int thenStart = condClose + 1, thenEnd = StatementEnd(thenStart);
                int elseStart = -1, elseEnd = -1;
                if (Is(thenEnd + 1, "else")) { elseStart = thenEnd + 2; elseEnd = StatementEnd(elseStart); }
                if (!m_ifs.Any(x => x.condStart == condOpen + 1))                             // local functions are walked twice
                    m_ifs.Add((condOpen + 1, condClose - 1, thenStart, thenEnd, elseStart, elseEnd));
                WalkStatement(thenStart, thenEnd);
                if (elseStart >= 0) WalkStatement(elseStart, elseEnd);
                return;
            }
            if ((Is(k, "for") || Is(k, "foreach") || Is(k, "while") || Is(k, "using") || Is(k, "lock") || Is(k, "fixed")) && Is(k + 1, "("))
            { int b = Match(k + 1) + 1; WalkStatement(b, StatementEnd(b)); return; }
            if (Is(k, "do")) { int b = k + 1; WalkStatement(b, StatementEnd(b)); return; }
            if (Is(k, "switch") && Is(k + 1, "(")) { int b = Match(k + 1) + 1; if (Is(b, "{")) WalkBlock(b + 1, Match(b) - 1); return; }
            if (Is(k, "try"))
            {
                int b = k + 1; WalkBlock(b + 1, Match(b) - 1); int endB = Match(b);
                while (Is(endB + 1, "catch") || Is(endB + 1, "finally"))
                {
                    int c = endB + 2; if (Is(c, "(")) c = Match(c) + 1;
                    if (Is(c, "when")) c = Match(c + 1) + 1;
                    WalkBlock(c + 1, Match(c) - 1); endB = Match(c);
                }
            }
        }

        /// The if conditions that decide whether token i runs (innermost last).
        public List<CsGuard> Guards(int i)
        {
            var r = new List<CsGuard>();
            foreach (var f in m_ifs.OrderBy(x => x.thenStart))
            {
                if (f.thenStart <= i && i <= f.thenEnd) r.Add(new CsGuard { Start = f.condStart, End = f.condEnd, Negated = false });
                else if (f.elseStart >= 0 && f.elseStart <= i && i <= f.elseEnd) r.Add(new CsGuard { Start = f.condStart, End = f.condEnd, Negated = true });
            }
            return r;
        }

        /// Index of the statement terminator ';' or ',' (declarator list) that ends the expression starting at s.
        public int ExpressionEnd(int s, int limit)
        {
            for (int k = s; k <= limit; k++)
            {
                if (IsOpen(k)) { k = Match(k); continue; }
                if (Is(k, "<")) { int g = GenericClose(k, limit); if (g > 0) { k = g; continue; } }
                if (Is(k, ";") || Is(k, ",") || Is(k, ")") || Is(k, "}") || Is(k, "]")) return k - 1;
            }
            return limit;
        }
    }
}
#endif
