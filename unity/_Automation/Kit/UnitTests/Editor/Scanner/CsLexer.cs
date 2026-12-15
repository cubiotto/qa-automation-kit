#if QA_AUTOMATION
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace QA.Automation.UnitTests.Scanner
{
    public enum CsTokenKind { Ident, Number, String, Interpolated, Char, Punct }

    /// One C# token. Value is the decoded text of a string or char literal; Parts holds an interpolated string
    /// as literal pieces and holes (the hole's source text, tokenized on demand).
    public sealed class CsToken
    {
        public CsTokenKind Kind; public string Text; public string Value; public int Line;
        public List<(bool hole, string text)> Parts;
        public override string ToString() => Text;
    }

    /// The scan met code it can't read. It becomes an "unparsed" fact with file:line, never a silent skip.
    public sealed class CsParseException : Exception
    {
        public string File; public int Line; public string What;
        public CsParseException(string file, int line, string what) : base($"{file}:{line}: {what}") { File = file; Line = line; What = what; }
    }

    /// A strict C# lexer (spike S12, D-048). Comments are dropped, literals decoded, and #if/#elif/#else/#endif
    /// evaluated with the scan's define set, so inactive branches never produce facts.
    public static class CsLexer
    {
        static readonly string[] s_punct3 = { "??=", "<<=", ">>=" };
        static readonly string[] s_punct2 = { "=>", "==", "!=", "<=", ">=", "&&", "||", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "??", "?.", "::" };

        public static List<CsToken> Tokenize(string text, string file, ISet<string> defines)
        {
            var list = new List<CsToken>();
            var cond = new Stack<(bool parentActive, bool taken, bool active)>();
            bool Active() => cond.Count == 0 || cond.Peek().active;
            int i = 0, line = 1, n = text.Length;
            bool lineStart = true;

            while (i < n)
            {
                char c = text[i];
                if (c == '\n') { line++; i++; lineStart = true; continue; }
                if (char.IsWhiteSpace(c)) { i++; continue; }

                if (c == '#' && lineStart)
                {
                    int end = text.IndexOf('\n', i); if (end < 0) end = n;
                    var directive = text.Substring(i + 1, end - i - 1);
                    var cut = directive.IndexOf("//", StringComparison.Ordinal);
                    if (cut >= 0) directive = directive.Substring(0, cut);
                    directive = directive.Trim();
                    var word = directive.Split(new[] { ' ', '\t' }, 2)[0];
                    var rest = directive.Length > word.Length ? directive.Substring(word.Length).Trim() : "";
                    switch (word)
                    {
                        case "if":
                        {
                            bool parent = Active(); bool v = parent && EvalDirective(rest, defines, file, line);
                            cond.Push((parent, v, v)); break;
                        }
                        case "elif":
                        {
                            if (cond.Count == 0) throw new CsParseException(file, line, "#elif without #if");
                            var f = cond.Pop(); bool v = f.parentActive && !f.taken && EvalDirective(rest, defines, file, line);
                            cond.Push((f.parentActive, f.taken || v, v)); break;
                        }
                        case "else":
                        {
                            if (cond.Count == 0) throw new CsParseException(file, line, "#else without #if");
                            var f = cond.Pop(); bool v = f.parentActive && !f.taken;
                            cond.Push((f.parentActive, true, v)); break;
                        }
                        case "endif":
                            if (cond.Count == 0) throw new CsParseException(file, line, "#endif without #if");
                            cond.Pop(); break;
                        // region, endregion, pragma, define, undef, nullable, line, warning, error: no effect on facts
                    }
                    i = end; continue;
                }

                if (!Active())
                {
                    // disabled text is not C#: skip the rest of the line, only directives count
                    int end = text.IndexOf('\n', i); i = end < 0 ? n : end; continue;
                }
                lineStart = false;

                if (c == '/' && i + 1 < n && text[i + 1] == '/') { int end = text.IndexOf('\n', i); i = end < 0 ? n : end; continue; }
                if (c == '/' && i + 1 < n && text[i + 1] == '*')
                {
                    int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (end < 0) throw new CsParseException(file, line, "unterminated /* comment");
                    for (int k = i; k < end; k++) if (text[k] == '\n') line++;
                    i = end + 2; continue;
                }

                // strings: "…", @"…", $"…", $@"…", @$"…"
                bool verbatim = false, interp = false; int j = i;
                while (j < n && (text[j] == '@' || text[j] == '$') && j - i < 2) { if (text[j] == '@') verbatim = true; else interp = true; j++; }
                if (j < n && text[j] == '"' && (verbatim || interp || j == i))
                {
                    if (j + 2 < n && text[j + 1] == '"' && text[j + 2] == '"' && !verbatim)
                        throw new CsParseException(file, line, "raw string literal (\"\"\") is not supported by the scanner");
                    int startLine = line;
                    var tok = ReadString(text, ref j, ref line, verbatim, interp, file);
                    tok.Line = startLine; tok.Text = text.Substring(i, j - i);
                    list.Add(tok); i = j; continue;
                }

                if (c == '\'')
                {
                    int k = i + 1; var sb = new StringBuilder();
                    while (k < n && text[k] != '\'')
                    {
                        if (text[k] == '\\') { sb.Append(Escape(text, ref k, file, line)); continue; }
                        if (text[k] == '\n') throw new CsParseException(file, line, "unterminated char literal");
                        sb.Append(text[k]); k++;
                    }
                    if (k >= n) throw new CsParseException(file, line, "unterminated char literal");
                    list.Add(new CsToken { Kind = CsTokenKind.Char, Text = text.Substring(i, k + 1 - i), Value = sb.ToString(), Line = line });
                    i = k + 1; continue;
                }

                if (char.IsLetter(c) || c == '_' || (c == '@' && i + 1 < n && (char.IsLetter(text[i + 1]) || text[i + 1] == '_')))
                {
                    int k = c == '@' ? i + 1 : i;
                    int s = k;
                    while (k < n && (char.IsLetterOrDigit(text[k]) || text[k] == '_')) k++;
                    list.Add(new CsToken { Kind = CsTokenKind.Ident, Text = text.Substring(s, k - s), Line = line });
                    i = k; continue;
                }

                if (char.IsDigit(c) || (c == '.' && i + 1 < n && char.IsDigit(text[i + 1])))
                {
                    int k = i;
                    if (c == '0' && i + 1 < n && (text[i + 1] == 'x' || text[i + 1] == 'X' || text[i + 1] == 'b' || text[i + 1] == 'B'))
                    {
                        k += 2; while (k < n && (Uri.IsHexDigit(text[k]) || text[k] == '_')) k++;
                    }
                    else
                    {
                        while (k < n && (char.IsDigit(text[k]) || text[k] == '_')) k++;
                        if (k + 1 < n && text[k] == '.' && char.IsDigit(text[k + 1])) { k++; while (k < n && (char.IsDigit(text[k]) || text[k] == '_')) k++; }
                        if (k < n && (text[k] == 'e' || text[k] == 'E'))
                        {
                            int e = k + 1; if (e < n && (text[e] == '+' || text[e] == '-')) e++;
                            if (e < n && char.IsDigit(text[e])) { k = e; while (k < n && char.IsDigit(text[k])) k++; }
                        }
                    }
                    while (k < n && "fFdDmMlLuU".IndexOf(text[k]) >= 0) k++;
                    list.Add(new CsToken { Kind = CsTokenKind.Number, Text = text.Substring(i, k - i), Line = line });
                    i = k; continue;
                }

                string p = null;
                foreach (var op in s_punct3) if (string.CompareOrdinal(text, i, op, 0, 3) == 0) { p = op; break; }
                if (p == null) foreach (var op in s_punct2) if (string.CompareOrdinal(text, i, op, 0, 2) == 0) { p = op; break; }
                if (p == null)
                {
                    if ("{}()[];,.:?+-*/%<>=!&|^~".IndexOf(c) < 0) throw new CsParseException(file, line, $"unexpected character '{c}'");
                    p = c.ToString();
                }
                // "?." before a digit is a ternary followed by a number (c ? .5 : 1)
                if (p == "?." && i + 2 < n && char.IsDigit(text[i + 2])) p = "?";
                list.Add(new CsToken { Kind = CsTokenKind.Punct, Text = p, Line = line });
                i += p.Length;
            }
            if (cond.Count != 0) throw new CsParseException(file, line, "#if without #endif");
            return list;
        }

        static CsToken ReadString(string text, ref int j, ref int line, bool verbatim, bool interp, string file)
        {
            int n = text.Length; j++;                                   // opening quote
            var value = new StringBuilder(); var parts = interp ? new List<(bool, string)>() : null;
            while (true)
            {
                if (j >= n) throw new CsParseException(file, line, "unterminated string");
                char c = text[j];
                if (c == '\n') { if (!verbatim) throw new CsParseException(file, line, "newline in string"); line++; }
                if (c == '"')
                {
                    if (verbatim && j + 1 < n && text[j + 1] == '"') { value.Append('"'); j += 2; continue; }
                    j++; break;
                }
                if (!verbatim && c == '\\') { value.Append(Escape(text, ref j, file, line)); continue; }
                if (interp && c == '{')
                {
                    if (j + 1 < n && text[j + 1] == '{') { value.Append('{'); j += 2; continue; }
                    parts.Add((false, value.ToString())); value.Clear();
                    int depth = 0, k = j + 1;
                    for (; k < n; k++)
                    {
                        char h = text[k];
                        if (h == '"' || h == '\'') throw new CsParseException(file, line, "a string inside an interpolation hole is not supported by the scanner");
                        if (h == '\n') throw new CsParseException(file, line, "newline in an interpolation hole");
                        if (h == '(' || h == '[' || h == '{') depth++;
                        else if (h == ')' || h == ']') depth--;
                        else if (h == '}') { if (depth == 0) break; depth--; }
                    }
                    if (k >= n) throw new CsParseException(file, line, "unterminated interpolation hole");
                    parts.Add((true, text.Substring(j + 1, k - j - 1)));
                    j = k + 1; continue;
                }
                if (interp && c == '}' && j + 1 < n && text[j + 1] == '}') { value.Append('}'); j += 2; continue; }
                value.Append(c); j++;
            }
            if (interp) { parts.Add((false, value.ToString())); return new CsToken { Kind = CsTokenKind.Interpolated, Parts = parts, Value = null }; }
            return new CsToken { Kind = CsTokenKind.String, Value = value.ToString() };
        }

        static string Escape(string text, ref int j, string file, int line)
        {
            if (j + 1 >= text.Length) throw new CsParseException(file, line, "bad escape");
            char e = text[j + 1]; j += 2;
            switch (e)
            {
                case 'n': return "\n"; case 't': return "\t"; case 'r': return "\r"; case '0': return "\0";
                case '\\': return "\\"; case '"': return "\""; case '\'': return "'";
                case 'a': return "\a"; case 'b': return "\b"; case 'f': return "\f"; case 'v': return "\v";
                case 'u':
                    if (j + 4 > text.Length) throw new CsParseException(file, line, "bad \\u escape");
                    var hex = text.Substring(j, 4); j += 4;
                    return ((char)int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString();
                case 'x':
                {
                    int k = j; while (k < text.Length && k - j < 4 && Uri.IsHexDigit(text[k])) k++;
                    var h = text.Substring(j, k - j); j = k;
                    return ((char)int.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString();
                }
                default: throw new CsParseException(file, line, $"unknown escape \\{e}");
            }
        }

        // ---- #if expressions: identifiers, true/false, !, &&, ||, ==, !=, parentheses
        static bool EvalDirective(string expr, ISet<string> defines, string file, int line)
        {
            int p = 0;
            bool r = Or(expr, ref p, defines, file, line);
            Skip(expr, ref p);
            if (p != expr.Length) throw new CsParseException(file, line, $"can't read #if expression '{expr}'");
            return r;
        }
        static void Skip(string s, ref int p) { while (p < s.Length && char.IsWhiteSpace(s[p])) p++; }
        static bool Or(string s, ref int p, ISet<string> d, string f, int l)
        {
            bool v = And(s, ref p, d, f, l);
            while (true) { Skip(s, ref p); if (p + 1 < s.Length && s[p] == '|' && s[p + 1] == '|') { p += 2; v |= And(s, ref p, d, f, l); } else return v; }
        }
        static bool And(string s, ref int p, ISet<string> d, string f, int l)
        {
            bool v = Eq(s, ref p, d, f, l);
            while (true) { Skip(s, ref p); if (p + 1 < s.Length && s[p] == '&' && s[p + 1] == '&') { p += 2; v &= Eq(s, ref p, d, f, l); } else return v; }
        }
        static bool Eq(string s, ref int p, ISet<string> d, string f, int l)
        {
            bool v = Unary(s, ref p, d, f, l);
            while (true)
            {
                Skip(s, ref p);
                if (p + 1 < s.Length && s[p] == '=' && s[p + 1] == '=') { p += 2; v = v == Unary(s, ref p, d, f, l); }
                else if (p + 1 < s.Length && s[p] == '!' && s[p + 1] == '=') { p += 2; v = v != Unary(s, ref p, d, f, l); }
                else return v;
            }
        }
        static bool Unary(string s, ref int p, ISet<string> d, string f, int l)
        {
            Skip(s, ref p);
            if (p < s.Length && s[p] == '!') { p++; return !Unary(s, ref p, d, f, l); }
            if (p < s.Length && s[p] == '(')
            {
                p++; bool v = Or(s, ref p, d, f, l); Skip(s, ref p);
                if (p >= s.Length || s[p] != ')') throw new CsParseException(f, l, $"missing ) in #if '{s}'");
                p++; return v;
            }
            int st = p; while (p < s.Length && (char.IsLetterOrDigit(s[p]) || s[p] == '_')) p++;
            if (st == p) throw new CsParseException(f, l, $"can't read #if expression '{s}'");
            var id = s.Substring(st, p - st);
            return id == "true" || (id != "false" && d.Contains(id));
        }
    }
}
#endif
