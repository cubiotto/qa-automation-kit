using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace QA.Automation
{
    // WP-AUTO step 4b-e (SIGNATURE_INDEX section 22): game rules judged while a person plays. A happening (a button, an
    // event, the board, a popup) opens a moment; the values just before are kept; after it the readings are taken until
    // they are the same twice in a row (settled) or the rule's Wait is over, the event up to the event time limit. PASS =
    // every reading the rule asks is what the rule makes of the value before. Pure logic (no Unity call): QAGameRules
    // feeds it on the phone, SELF-VAL-013/014 with fake looks.

    public sealed class GameRulesEngine
    {
        /// The readings are taken at least this long after the happening; the event may come this long before it.
        public const double SettleMin = 0.3, DefaultWait = 1.0, EventBefore = 1.0;
        /// A fossil drawn this soon after a button or an event happening belongs to it (a magnifier, Continue).
        public const double AbsorbSec = 2.0;
        public static readonly string[] AllReadings = { "screen", "save", "stored", "event" };

        readonly List<GameRule> _rules;
        readonly Dictionary<string, RuleFeature> _features = new Dictionary<string, RuleFeature>(StringComparer.OrdinalIgnoreCase);
        readonly List<RuleHappening> _happenings;
        readonly Func<string, int?> _stored;
        readonly double _eventWait;
        readonly List<Moment> _open = new List<Moment>();
        readonly List<(int seq, double t, string name, IDictionary<string, object> ps)> _recent = new List<(int, double, string, IDictionary<string, object>)>();
        readonly Dictionary<string, int?> _lastSeen = new Dictionary<string, int?>();
        /// Fix 2026-10-22 (owner's run 14:46): each event's value goes to one action only, per feature (seq, feature).
        readonly HashSet<(int, string)> _usedEvents = new HashSet<(int, string)>();
        /// The looks of the last HistorySec, oldest first: a board change is drawn a little after the save changes (the
        /// level-1 tutorial animates its fossils), so "before" comes from the look before the drawing started.
        readonly List<GameLook> _history = new List<GameLook>();
        public const double HistorySec = 1.5, DrawLagSec = 0.6;
        GameLook _prev;
        int _nextId = 1, _eventSeq;
        bool _levelEnded;                                                    // the moment being opened also ended the level

        public readonly List<ValRuleRow> Rows = new List<ValRuleRow>();
        /// Rules that can't be judged in this game (a feature or a when the game map doesn't know), in plain words.
        public readonly List<string> Problems = new List<string>();
        /// qa.rules.plant: the next judged reading is changed by one and the row marked PLANTED (it must FAIL).
        public bool PlantNext;

        sealed class Entry
        {
            public GameRule rule; public RuleFeature f; public List<string> asked; public double deadline;
            public int? before, refBefore; public Dictionary<string, int?> last; public int stable; public string how;
            public int? save, eventVal; public bool left, done;
            /// Another action on the same feature came before this one was judged: its readings were taken just before
            /// that action (cut = no look in between, so screen and save can't be told apart: not seen).
            public bool frozen, cut;
        }
        sealed class Moment { public int id; public double t0; public RuleHappening h; public List<Entry> entries = new List<Entry>(); public bool cancelled, levelEnded; }

        public GameRulesEngine(IEnumerable<GameRule> rules, IEnumerable<RuleFeature> features, IEnumerable<RuleHappening> happenings, double eventWaitSec, Func<string, int?> stored)
        {
            _rules = (rules ?? new GameRule[0]).ToList();
            foreach (var f in features ?? new RuleFeature[0]) { _features[f.id] = f; if (!string.IsNullOrEmpty(f.name)) _features[f.name] = f; }
            _happenings = (happenings ?? new RuleHappening[0]).ToList();
            _eventWait = eventWaitSec; _stored = stored ?? (_ => null);
            foreach (var r in _rules)
            {
                foreach (var name in Split(r.feature)) if (!_features.ContainsKey(name)) Problems.Add($"{r.id}: '{name}' is not a feature this game shows or saves");
                if (!_happenings.Any(h => Same(h.word, r.when))) Problems.Add($"{r.id}: '{r.when}' is not something the phone notices in this game");
            }
        }

        public int RuleCount => _rules.Count;
        public int OpenCount => _open.Count;

        // ------------------------------------------------------------------ inputs
        /// A game button was pressed (its handler already ran: the values just before are the previous look's).
        public void Press(string action, double t)
        {
            foreach (var h in _happenings.Where(h => h.by == "button" && h.what == action)) Open(h, t);
        }

        /// A tracking event (every one, watched or not: a rule may wait for it).
        public void Event(string name, IDictionary<string, object> ps, double t)
        {
            var seq = ++_eventSeq;
            _recent.Add((seq, t, name, ps)); _recent.RemoveAll(x => x.t < t - EventBefore - 2);
            foreach (var m in _open) Hear(m, seq, name, ps, t);
            foreach (var h in _happenings.Where(h => h.by == "event" && h.what == name && Matches(h.eventMatch, ps))) Open(h, t);
        }

        /// One look at the game (every poll): the board and popup happenings, then the open moments' readings.
        public void Look(GameLook look)
        {
            if (_prev != null)
            {
                // the same board: still drawn, nothing taken away. The level may have moved on in this very frame: the last
                // fossil wins the level, and the game clears that level's save at once (GameManager.Logic.cs:274-278)
                var levelEnded = look.level != _prev.level;
                var sameBoard = look.fossilsShown >= 0 && _prev.fossilsShown >= 0 && look.fossilsShown >= _prev.fossilsShown && look.wrongShown >= _prev.wrongShown;
                if (sameBoard && look.wrongShown > _prev.wrongShown)
                    foreach (var h in _happenings.Where(h => h.by == "cells" && h.what == "wrong")) Open(h, look.t, BoardBase(look.t, x => x.wrongShown == _prev.wrongShown));
                // a fossil a magnifier or Continue revealed belongs to that action; not one revealed by hand while a level won
                // is being judged (fix 2026-10-22: level 2's last fossil had no row)
                var fossilFeatures = _happenings.Where(h => h.by == "cells" && h.what == "fossil").SelectMany(h => _rules.Where(r => Same(r.when, h.word))).SelectMany(r => Split(r.feature)).Select(n => _features.TryGetValue(n, out var ff) ? ff.id : n).ToList();
                if (sameBoard && look.fossilsShown > _prev.fossilsShown && !_open.Any(m => m.h.by != "cells" && look.t - m.t0 <= AbsorbSec && m.entries.Any(x => fossilFeatures.Contains(x.f.id))))
                    { _levelEnded = levelEnded; foreach (var h in _happenings.Where(h => h.by == "cells" && h.what == "fossil")) Open(h, look.t, BoardBase(look.t, x => x.fossilsShown == _prev.fossilsShown)); _levelEnded = false; }
                if (look.screen != _prev.screen) foreach (var h in _happenings.Where(h => h.by == "popup" && h.what == look.screen)) Open(h, look.t);
            }
            foreach (var m in _open) foreach (var e in m.entries.Where(x => !x.done)) Read(m, e, look);
            foreach (var kv in look.onScreen) if (kv.Value != null) _lastSeen[kv.Key] = kv.Value;
            _prev = look;
            _history.Add(look); _history.RemoveAll(x => x.t < look.t - HistorySec);
        }

        /// The look "before" a board change: going back from the newest look, the earliest one (at most DrawLagSec old)
        /// that still shows the board as it was. The save changes before the board is drawn, so the newest look alone
        /// may already hold the new value (the owner's run 14:46, row #2).
        GameLook BoardBase(double now, Func<GameLook, bool> asBefore)
        {
            GameLook b = _prev;
            for (int i = _history.Count - 1; i >= 0; i--)
            {
                var x = _history[i];
                if (x.t < now - DrawLagSec || x.level != _prev.level || !asBefore(x)) break;
                b = x;
            }
            return b;
        }

        /// Judges what is ready (or past its time); the rows added.
        public List<ValRuleRow> Tick(double t, bool finishing = false)
        {
            var added = new List<ValRuleRow>();
            foreach (var m in _open)
                foreach (var e in m.entries.Where(x => !x.done))
                {
                    var ready = m.cancelled || finishing || t >= e.deadline || Ready(m, e, t);
                    if (!ready) continue;
                    e.done = true;
                    var row = Judge(m, e, t);
                    Rows.Add(row); added.Add(row);
                }
            _open.RemoveAll(m => m.entries.All(e => e.done));
            return added;
        }

        public List<ValRuleRow> Finish(double t) => Tick(t, finishing: true);

        // ------------------------------------------------------------------ moments
        void Open(RuleHappening h, double t, GameLook baseLook = null)
        {
            var rules = _rules.Where(r => Same(r.when, h.word)).ToList();
            if (rules.Count == 0) return;
            var b = baseLook ?? _prev;
            if (h.ifCond != null && !Cond(h.ifCond, b)) return;
            var m = new Moment { id = _nextId++, t0 = t, h = h, levelEnded = _levelEnded };
            foreach (var r in rules)
                foreach (var name in Split(r.feature))
                {
                    if (!_features.TryGetValue(name, out var f)) continue;
                    var asked = string.IsNullOrWhiteSpace(r.readings) ? AllReadings.Where(x => Has(f, x)).ToList() : Split(r.readings).Select(x => x.ToLowerInvariant()).Where(x => AllReadings.Contains(x)).ToList();
                    var wait = r.waitSec ?? DefaultWait;
                    var e = new Entry { rule = r, f = f, asked = asked, deadline = t + Math.Max(wait, asked.Contains("event") ? _eventWait : 0) };
                    e.before = b?.Save(f.id) ?? b?.Screen(f.id) ?? (_lastSeen.TryGetValue(f.id, out var s) ? s : null);
                    var refName = RefFeature(r.change);
                    if (refName != null && _features.TryGetValue(refName, out var rf)) e.refBefore = _lastSeen.TryGetValue(rf.id, out var rv) ? rv : null;
                    // Fix 2026-10-22 (owner's run 14:46, rows #8, #30, #31): an earlier action on the same feature that is
                    // still waiting is judged with the readings taken just before this one
                    foreach (var old in _open.SelectMany(o => o.entries.Select(x => (o, x))).Where(p => !p.x.done && !p.x.frozen && p.x.f.id == f.id && !p.o.h.comeBack))
                        Freeze(old.o, old.x, b, e);
                    m.entries.Add(e);
                }
            if (m.entries.Count == 0) return;
            _open.Add(m);
            foreach (var x in _recent.Where(x => x.t >= t - EventBefore)) Hear(m, x.seq, x.name, x.ps, x.t);
        }

        /// The older entry takes its readings from the look just before the newer action. With no look in between
        /// (two taps inside one look), its screen and save can't be told apart: they are not seen, and the newer one
        /// starts from what the older one should have reached.
        void Freeze(Moment om, Entry old, GameLook b, Entry newer)
        {
            old.frozen = true;
            if (b == null || b.t < om.t0)                                    // the look that noticed the older action already shows it
            {
                old.cut = true; old.last = null; old.save = null; old.how = "another action came before it could be read";
                var exp = Expected(old.rule.change, old.before, old.refBefore, out _, out _);
                if (exp != null) newer.before = exp;
                return;
            }
            var v = ScreenOf(om, old, b, out var how);
            old.last = new Dictionary<string, int?> { [old.f.id] = v }; old.how = how; old.stable = 2;
            old.save = b.Save(old.f.id) ?? old.save;
        }

        void Hear(Moment m, int seq, string name, IDictionary<string, object> ps, double t)
        {
            if (m.h.cancelOn != null && m.h.cancelOn == name && t >= m.t0) { m.cancelled = true; return; }
            if (t < m.t0 - EventBefore) return;
            foreach (var e in m.entries.Where(x => !x.done && x.eventVal == null && x.f.HasEvent && x.f.eventName == name))
                if (!_usedEvents.Contains((seq, e.f.id)) && Matches(e.f.eventMatch, ps) && Matches(m.h.eventMatch, ps) && ps.TryGetValue(e.f.eventParam, out var v) && TryInt(v, out var n))
                { e.eventVal = n; _usedEvents.Add((seq, e.f.id)); }
            if (_usedEvents.Count > 500) _usedEvents.RemoveWhere(u => u.Item1 < _eventSeq - 200);
        }

        /// The screen value this entry reads: on the happening's judge screen when the feature is drawn there.
        static int? ScreenOf(Moment m, Entry e, GameLook look, out string how)
        {
            how = null;
            if (m.h.judgeOn != null && e.f.screens != null && e.f.screens.Contains(m.h.judgeOn))
            {
                if (look.onScreenAt == null || !look.onScreenAt.TryGetValue(m.h.judgeOn, out var at) || !at.TryGetValue(e.f.id, out var v)) return null;
                look.how.TryGetValue(m.h.judgeOn + "/" + e.f.id, out how);
                return v;
            }
            look.how.TryGetValue(e.f.id, out how);
            return look.Screen(e.f.id);
        }

        void Read(Moment m, Entry e, GameLook look)
        {
            if (e.frozen) return;                                            // its readings were taken before the next action
            e.save = look.Save(e.f.id) ?? e.save;
            if (look.t < m.t0 + SettleMin) return;
            var v = ScreenOf(m, e, look, out var how);
            if (m.h.comeBack && !e.left) { if (v == null) e.left = true; return; }   // the level must be left before it is back
            if (v == null) { e.stable = 0; return; }
            var cur = new Dictionary<string, int?> { [e.f.id] = v };
            e.stable = e.last != null && e.last[e.f.id] == v ? e.stable + 1 : 1;
            e.last = cur; e.how = how;
        }

        bool Ready(Moment m, Entry e, double t)
        {
            if (t < m.t0 + SettleMin && !e.frozen) return false;
            if (e.asked.Contains("screen") && e.f.screen && e.stable < 2 && !e.frozen) return false;
            if (e.asked.Contains("event") && e.f.HasEvent && e.eventVal == null) return false;
            if (m.h.comeBack && !e.left) return false;
            return true;
        }

        ValRuleRow Judge(Moment m, Entry e, double t)
        {
            var r = e.rule; var f = e.f;
            var row = new ValRuleRow { id = Rows.Count + 1, t = Math.Round(t, 1), rule = r.id, feature = f.id, name = f.name ?? f.id, when = m.h.word, change = r.change, row = r.row, before = e.before, asked = e.asked.ToList() };
            row.screen = e.last != null && e.last.TryGetValue(f.id, out var sv) ? sv : null; row.screenHow = e.how;
            row.save = e.save;
            if (e.asked.Contains("stored") && !m.cancelled) row.stored = _stored(f.id);
            row.@event = e.eventVal;
            if (PlantNext && !m.cancelled)
            {
                PlantNext = false; row.planted = true;
                if (row.screen != null) row.screen += 1; else if (row.save != null) row.save += 1;
            }
            var exp = Expected(r.change, e.before, e.refBefore, out var text, out var range);
            row.expected = exp; row.expectedText = text;
            var head = $"{Cap(m.h.word)} · {row.name} ({r.id})";
            if (m.cancelled) { row.verdict = "SKIPPED"; row.says = $"{head}: not judged, {m.h.cancelOn} came first (the level started again)"; return row; }
            if (exp == null && range == null)
            {
                row.verdict = "NOT SEEN";
                row.says = $"{head}: the value before isn't known (the session started after it was shown), so '{r.change}' can't be worked out";
                return row;
            }
            // Fix 2026-10-22 (owner's run 14:46, row #13): a tap or a board redraw that changed nothing anywhere (the hint
            // tutorial's step, a hint already showing) is not the rule's happening; a board change is always judged (4b-f: a
            // missing wrong-tap popup must fail)
            if (!row.planted && m.h.by == "button" && exp != null && e.before != null && exp != e.before && row.@event == null &&
                (row.screen ?? e.before) == e.before && (row.save ?? e.before) == e.before && (row.screen != null || row.save != null))
            {
                row.verdict = "SKIPPED";
                row.says = $"{head}: not judged, nothing changed (still {e.before} on screen and in the save, no event): " +
                           (m.h.by == "button" ? "the game did not use the tap (a tutorial step, or one already in use)" : "the board only redrew a fossil already counted");
                return row;
            }
            var parts = new List<string>(); bool wrong = false, notSeen = false;
            void Check(string what, string words, int? v, bool has, string missing, bool missingFails)
            {
                if (e.cut && v == null && (what == "screen" || what == "save")) { if (e.asked.Contains(what) && has) { parts.Add($"{words}: not read (the next action came first)"); notSeen = true; } return; }
                if (!e.asked.Contains(what) || !has) return;
                if (v == null) { parts.Add($"{words}: {missing}{(missingFails ? " (wrong)" : "")}"); if (missingFails) wrong = true; else notSeen = true; return; }
                var ok = exp != null ? v == exp : range(v.Value);
                if (!ok) wrong = true;
                parts.Add($"{words} {v}{(ok ? "" : " (wrong)")}");
            }
            var waited = Num(Math.Max(e.deadline - m.t0, 0));
            Check("screen", "on screen", row.screen, f.screen, $"not seen within {waited} s", false);
            if (m.levelEnded && (e.asked.Contains("save") || e.asked.Contains("stored")))
                parts.Add("save not judged: this action won the level, and the game clears the level's save at a win");   // fix 2026-10-22
            else
            {
                Check("save", "in the save", row.save, f.save, "not readable", true);
                Check("stored", "stored", row.stored, f.stored, "not readable", true);
            }
            Check("event", $"in {f.eventName}.{f.eventParam}", row.@event, f.HasEvent, $"not sent within {waited} s", true);
            row.verdict = wrong ? "FAIL" : notSeen ? "NOT SEEN" : "PASS";
            row.says = $"{head}: {(wrong ? "the rule says " : "")}{text}{(wrong ? ", but " : "; ")}{string.Join(", ", parts)}{(row.planted ? " (PLANTED)" : "")}";
            return row;
        }

        // ------------------------------------------------------------------ the rule's change
        /// What the rule makes of the value before: a number (with the sum in words), or a test for a range or a list.
        public static int? Expected(string change, int? before, int? refBefore, out string text, out Func<int, bool> range)
        {
            range = null; text = change;
            var c = (change ?? "").Trim();
            int n;
            if (c == "same") { text = before == null ? "the same" : $"the same ({before})"; return before; }
            if (c == "flips") { text = before == null ? "switched" : $"switched {(before == 0 ? "off to on" : "on to off")}"; return before == null ? (int?)null : before == 0 ? 1 : 0; }
            if ((c.StartsWith("+") || c.StartsWith("-")) && int.TryParse(c.Substring(1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
            {
                var sign = c[0] == '+' ? 1 : -1;
                if (before == null) return null;
                var v = before.Value + sign * n; text = $"{before} {c[0]} {n} = {v}"; return v;
            }
            if (c.StartsWith("+") && RefFeature(c) != null)
            {
                if (before == null || refBefore == null) { text = $"{before?.ToString() ?? "?"} + the {RefFeature(c)} shown ({refBefore?.ToString() ?? "not seen"})"; return null; }
                var v = before.Value + refBefore.Value; text = $"{before} + {refBefore} ({RefFeature(c)}) = {v}"; return v;
            }
            if (c.StartsWith("=") && int.TryParse(c.Substring(1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) { text = $"{n}"; return n; }
            if (c.StartsWith("!=") && int.TryParse(c.Substring(2).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) { text = $"not {n}"; range = v => v != n; return null; }
            if (c.StartsWith("range:"))
            {
                var p = c.Substring(6).Split(new[] { ".." }, StringSplitOptions.None);
                int lo = int.MinValue, hi = int.MaxValue;
                if (p.Length == 2 && (p[0] == "" || int.TryParse(p[0], out lo)) && (p[1] == "" || int.TryParse(p[1], out hi))) { text = $"from {(p[0] == "" ? "any" : p[0])} to {(p[1] == "" ? "any" : p[1])}"; range = v => v >= lo && v <= hi; }
                return null;
            }
            if (c.StartsWith("in:"))
            {
                var set = c.Substring(3).Split('|').Select(x => int.TryParse(x.Trim(), out var k) ? (int?)k : null).Where(x => x != null).Select(x => x.Value).ToList();
                text = "one of " + string.Join(", ", set); range = v => set.Contains(v); return null;
            }
            return null;
        }

        /// "+Chapter reward hint" -> "Chapter reward hint" (a feature whose shown value is added); null otherwise.
        public static string RefFeature(string change)
        {
            var c = (change ?? "").Trim();
            if (!c.StartsWith("+")) return null;
            var rest = c.Substring(1).Trim();
            return rest.Length > 0 && !char.IsDigit(rest[0]) ? rest : null;
        }

        // ------------------------------------------------------------------ helpers
        bool Cond(string cond, GameLook prev)
        {
            if (prev == null) return false;
            var op = cond.Contains(">") ? '>' : '=';
            var p = cond.Split(op);
            if (p.Length != 2 || !int.TryParse(p[1].Trim(), out var n)) return false;
            var key = p[0].Trim();
            int? v = _features.TryGetValue(key, out var f) ? prev.Save(f.id) ?? prev.Screen(f.id) : prev.prefs.TryGetValue(key, out var pv) ? pv : (int?)null;
            return v != null && (op == '>' ? v > n : v == n);
        }

        static bool Has(RuleFeature f, string reading) => reading == "screen" ? f.screen : reading == "save" ? f.save : reading == "stored" ? f.stored : f.HasEvent;
        static bool Matches(Dictionary<string, string> match, IDictionary<string, object> ps) =>
            match == null || match.All(kv => ps != null && ps.TryGetValue(kv.Key, out var v) && string.Equals(Convert.ToString(v, CultureInfo.InvariantCulture), kv.Value, StringComparison.OrdinalIgnoreCase));
        static bool TryInt(object v, out int n)
        {
            n = 0;
            switch (v)
            {
                case long l: n = (int)l; return true;
                case int i: n = i; return true;
                case double d: n = (int)Math.Round(d); return true;
                case string s: return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
                default: return false;
            }
        }
        static bool Same(string a, string b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        static List<string> Split(string s) => (s ?? "").Split(';', ',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
        static string Num(double d) => d.ToString("0.#", CultureInfo.InvariantCulture);

        public (int pass, int fail, int notSeen, int skipped) Counts() => Count(Rows);
        public static (int pass, int fail, int notSeen, int skipped) Count(IEnumerable<ValRuleRow> rows)
        {
            var real = (rows ?? new ValRuleRow[0]).Where(r => !r.planted).ToList();
            return (real.Count(r => r.verdict == "PASS"), real.Count(r => r.verdict == "FAIL"), real.Count(r => r.verdict == "NOT SEEN"), real.Count(r => r.verdict == "SKIPPED"));
        }
        public string Result => Counts().fail > 0 ? "FAIL" : "PASS";
    }
}
