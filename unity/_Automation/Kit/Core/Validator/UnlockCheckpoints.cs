using System;
using System.Collections.Generic;
using System.Linq;

namespace QA.Automation
{
    // Unlock checkpoints (SIGNATURE_INDEX section 3.6, RULES R15.8, D-041). Pure logic, no Unity call: the adapter's
    // IUnlockProbe reads the game, this file decides. Every row compares three things: the expected state from
    // unlock_flow (frozen, D-037), the code state (the game's own rule now) and what is on screen.

    /// How Core reads one game's unlock flow (the adapter implements it; DinoUnlockProbe for DinoDoku).
    public interface IUnlockProbe
    {
        /// The code's level (UserData.Level), -1 when the save isn't loaded.
        int Level { get; }
        /// The gameplay screen is visible (also when a popup is on top of it).
        bool GameplayShown { get; }
        /// Every feature id this probe can read.
        IReadOnlyList<string> Features { get; }
        /// The features to read at a checkpoint (gameplay.enter, level.change, screen.change) with this screen on top.
        IReadOnlyList<string> FeaturesAt(string checkpoint, string screen);
        UnlockFact Read(string feature, string checkpoint);
        /// The game constant the code state of this feature comes from ("Type.NAME"), or null.
        string Constant(string feature);
    }

    /// One feature as the probe sees it now. States use the unlock vocabulary of SIGNATURE_INDEX section 5.1.
    public sealed class UnlockFact
    {
        public string Feature;
        public string Code, CodeHow;                 // what the game's rule decides now, and how
        public string Screen, ScreenHow;             // what is on screen; Screen null = not a Unity screen fact (ad SDK)
        public string CodeLabel, ScreenLabel;        // the lock's "LEVEL n" text (null when no lock is shown)
        public bool? DoneBefore;                     // tutorials: completed before this checkpoint (game state)
        public string Skip;                          // not judgeable now, and why
        public double WaitSec;                       // the screen may still change for this long (pop-in, ad load)
        public string OnTimeout = "FAIL";            // what a code/screen disagreement becomes at the deadline
        public string Key => $"{Code}|{Screen}|{Skip}|{CodeLabel}|{ScreenLabel}";
    }

    /// One unlock check (REPORT_FORMATS section 10.2).
    [Serializable]
    public sealed class ValUnlockRow
    {
        public int id; public double t; public int level;
        public string checkpoint, feature, expected, code, screen, verdict, detail;
        public string codeHow, screenHow, source, row; public int revision;
        public double? deadline;                     // PENDING until then
        public bool planted;
        public string screenshot;
        public FindingRecord finding;
        public override string ToString() =>
            $"L{level} {checkpoint} {feature}: expected {expected} · code {code} · screen {screen ?? "n/a"} -> {verdict}{(detail != null ? " (" + detail + ")" : "")}";
    }

    /// What the session journal keeps of the unlock checkpoints.
    [Serializable]
    public sealed class UnlockEngineState
    {
        public List<ValUnlockRow> rows = new List<ValUnlockRow>();
        public Dictionary<string, string> last = new Dictionary<string, string>();    // feature -> fact key of its last row
        public List<ValNotSeen> notSeen = new List<ValNotSeen>();
        public int nextId = 1;
        public bool finished;
    }

    public static class UnlockJudge
    {
        public const string OnceSource = "RULES R15.8: a tutorial shows once";
        public const string PopupSource = "RULES R15.8: a popup's button is inside the screen, active and not covered";

        /// The spec's state at a level: after from unlockLevel on (up to untilLevel), else before.
        public static string Expected(UnlockSpec u, int level) =>
            level >= u.unlockLevel && (u.untilLevel == null || level <= u.untilLevel.Value) ? u.after : u.before;

        /// The verdict rules of SIGNATURE_INDEX section 3.6. waiting = the fact's WaitSec hasn't passed yet.
        public static (string verdict, string detail) Judge(string expected, string code, string screen, string skip, bool waiting, string onTimeout = "FAIL")
        {
            if (skip != null) return ("SKIPPED", skip);
            if (screen != null && !Same(code, screen))
                return waiting ? ("PENDING", $"code says {code}, screen shows {screen} (waiting for the screen to settle)")
                               : (onTimeout, $"code says {code}, screen shows {screen}");
            if (!Same(expected, code))
                return ("FAIL", screen == null ? $"expected {expected}, code says {code} (not on screen: judged on the code)" : $"expected {expected}, code and screen say {code}");
            return ("PASS", screen == null ? "not on screen: judged on the code" : null);
        }

        static bool Same(string a, string b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);
    }

    /// The checkpoints of one session. Row rules are in SIGNATURE_INDEX section 3.6.
    public sealed class UnlockCheckpoints
    {
        UnlockFlowSpec _spec;
        readonly IUnlockProbe _probe;
        UnlockEngineState _s = new UnlockEngineState();

        public UnlockCheckpoints(UnlockFlowSpec spec, IUnlockProbe probe) { _spec = spec; _probe = probe; }

        public IReadOnlyList<ValUnlockRow> Rows => _s.rows;
        public IReadOnlyList<ValNotSeen> NotSeen => _s.notSeen;
        public UnlockFlowSpec Spec => _spec;
        public void UseSpec(UnlockFlowSpec spec) { if (spec != null) _spec = spec; }

        public UnlockEngineState Save() => _s;
        public void Restore(UnlockEngineState state) { if (state != null) _s = state; }

        IEnumerable<UnlockSpec> Unlocks => _spec?.unlocks ?? Enumerable.Empty<UnlockSpec>();
        UnlockSpec ByFeature(string f) => Unlocks.FirstOrDefault(u => u.feature == f);
        UnlockSpec ByTutorial(string f) => Unlocks.FirstOrDefault(u => !string.IsNullOrEmpty(u.tutorial) && u.tutorial == f);

        /// Reads the checkpoint's features and writes their rows. screen = the screen on top.
        public List<ValUnlockRow> Checkpoint(string kind, double t, int level, string screen)
        {
            var added = new List<ValUnlockRow>();
            if (_probe == null) return added;
            foreach (var feature in _probe.FeaturesAt(kind, screen) ?? new List<string>())
            {
                UnlockFact f;
                try { f = _probe.Read(feature, kind); }
                catch (Exception e) { f = new UnlockFact { Feature = feature, Skip = "the probe failed: " + e.Message }; }
                if (f == null) continue;
                // back on gameplay after a popup: only what changed since the feature's last row. A popup or a tutorial
                // popup is a new appearance each time, so it always gets its row
                var repeatable = feature.StartsWith("popup.", StringComparison.Ordinal) || feature.StartsWith("tut.", StringComparison.Ordinal);
                if (kind == "screen.change" && !repeatable && _s.last.TryGetValue(feature, out var key) && key == f.Key) continue;
                foreach (var r in RowsOf(kind, t, level, f, planted: false)) added.Add(r);
            }
            return added;
        }

        /// qa.val.unlock.plant: the real fact of a feature with its screen state flipped. Must come out FAIL.
        public ValUnlockRow Plant(double t, int level, string feature)
        {
            if (_probe == null) return null;
            var f = _probe.Read(feature, "gameplay.enter") ?? new UnlockFact { Feature = feature };
            f.Skip = null; f.WaitSec = 0;
            f.Screen = Flip(f.Code);
            f.ScreenHow = $"PLANTED: the screen fact is flipped to {f.Screen} (was: {f.ScreenHow})";
            return RowsOf("planted", t, level, f, planted: true).FirstOrDefault();
        }

        static string Flip(string state) =>
            state == "locked" ? "usable" : state == "usable" ? "locked" : state == "shown" ? "hidden" : state == "hidden" ? "shown" : "locked";

        List<ValUnlockRow> RowsOf(string kind, double t, int level, UnlockFact f, bool planted)
        {
            var list = new List<ValUnlockRow>();
            var u = ByFeature(f.Feature);
            string expected, source = null, row = null;
            if (u != null) { expected = UnlockJudge.Expected(u, level); source = u.source; row = u.row; }
            else if (f.Feature.StartsWith("tut.", StringComparison.Ordinal))
            {
                var tu = ByTutorial(f.Feature);
                var done = f.DoneBefore == true;
                if (tu != null)
                {
                    // written at its own level, or whenever code or screen says it is shown
                    expected = level == tu.unlockLevel && !done ? "shown" : "none";
                    if (!planted && level != tu.unlockLevel && f.Code != "shown" && f.Screen != "shown") return list;
                    source = $"{tu.source} (tutorial of {tu.feature} at level {tu.unlockLevel}); {UnlockJudge.OnceSource}"; row = tu.row;
                }
                else
                {
                    expected = done ? "none" : "shown";
                    if (!planted && done && f.Code != "shown" && f.Screen != "shown") return list;
                    source = UnlockJudge.OnceSource;
                }
            }
            else if (f.Feature.StartsWith("popup.", StringComparison.Ordinal)) { expected = "usable"; source = UnlockJudge.PopupSource; }
            else return list;                                              // nothing expects it

            list.Add(Make(kind, t, level, f.Feature, expected, f.Code, f.Screen, f.Skip, f, source, row, planted));
            // the lock's label, whenever the screen shows the lock
            if (u != null && !string.IsNullOrEmpty(u.lockedLabel) && f.Screen == "locked" && f.Skip == null && !planted)
                list.Add(Make(kind, t, level, f.Feature + ".label", u.lockedLabel, f.CodeLabel, f.ScreenLabel ?? "(no text)", null, f, u.source, u.row, false, label: true));
            if (!planted) _s.last[f.Feature] = f.Key;
            return list;
        }

        ValUnlockRow Make(string kind, double t, int level, string feature, string expected, string code, string screen, string skip,
                          UnlockFact f, string source, string row, bool planted, bool label = false)
        {
            var waiting = !label && f.WaitSec > 0;
            var (verdict, detail) = UnlockJudge.Judge(expected, code, screen, skip, waiting, f.OnTimeout);
            var r = new ValUnlockRow
            {
                id = _s.nextId++, t = t, level = level, checkpoint = kind, feature = feature, expected = expected, code = code, screen = screen,
                verdict = verdict, detail = detail, codeHow = f.CodeHow, screenHow = label ? $"label text on screen: '{f.ScreenLabel}'" : f.ScreenHow,
                source = source, row = row, revision = _spec?.revision ?? 0, planted = planted,
            };
            if (label) r.codeHow = $"label text the code writes: '{f.CodeLabel}'";
            if (verdict == "PENDING") r.deadline = t + f.WaitSec;
            if (planted) r.detail = "PLANTED control (qa.val.unlock.plant): " + detail;
            _s.rows.Add(r);
            return r;
        }

        /// Re-reads PENDING rows; returns the rows that got their final verdict.
        public List<ValUnlockRow> Tick(double t)
        {
            var done = new List<ValUnlockRow>();
            if (_probe == null) return done;
            foreach (var r in _s.rows.Where(x => x.verdict == "PENDING").ToList())
            {
                UnlockFact f;
                try { f = _probe.Read(r.feature, r.checkpoint); } catch (Exception e) { f = new UnlockFact { Feature = r.feature, Skip = "the probe failed: " + e.Message }; }
                if (f == null) continue;
                var waiting = r.deadline != null && t < r.deadline.Value;
                var (verdict, detail) = UnlockJudge.Judge(r.expected, f.Code, f.Screen, f.Skip, waiting, f.OnTimeout);
                if (verdict == "PENDING") continue;
                r.code = f.Code; r.screen = f.Screen; r.codeHow = f.CodeHow; r.screenHow = f.ScreenHow;
                r.verdict = verdict; r.detail = (detail != null ? detail + " · " : "") + $"settled at {ValidationEngine.Num(t)} s";
                r.deadline = null;
                _s.last[r.feature] = f.Key;
                done.Add(r);
            }
            return done;
        }

        /// End of session: rows still waiting are NOT SEEN; spec features never judged are listed.
        public void Finish(double t)
        {
            if (_s.finished) return;
            _s.finished = true;
            foreach (var r in _s.rows.Where(x => x.verdict == "PENDING"))
            {
                r.verdict = "NOT SEEN"; r.detail = (r.detail != null ? r.detail + " · " : "") + "the session ended while waiting"; r.deadline = null;
            }
            var probed = new HashSet<string>(_probe?.Features ?? new List<string>());
            foreach (var u in Unlocks)
            {
                if (!probed.Contains(u.feature))
                    _s.notSeen.Add(new ValNotSeen { what = $"unlock {u.feature}: no probe reads it in this game", source = u.row });
                else if (!_s.rows.Any(r => !r.planted && r.feature == u.feature && r.verdict != "SKIPPED"))
                    _s.notSeen.Add(new ValNotSeen { what = $"unlock {u.feature}: no checkpoint judged it in this session (it unlocks at level {u.unlockLevel})", source = u.row });
                if (!string.IsNullOrEmpty(u.tutorial) && probed.Contains(u.tutorial) && !_s.rows.Any(r => !r.planted && r.feature == u.tutorial && r.verdict != "SKIPPED"))
                    _s.notSeen.Add(new ValNotSeen { what = $"tutorial {u.tutorial}: level {u.unlockLevel} was not entered in this session", source = u.row });
            }
        }

        public ValCounts Counts()
        {
            var c = new ValCounts();
            foreach (var r in _s.rows.Where(x => !x.planted))
                switch (r.verdict)
                {
                    case "PASS": c.pass++; break;
                    case "FAIL": c.fail++; break;
                    case "PENDING": c.pending++; break;
                    case "NOT SEEN": c.notSeen++; break;
                    case "SKIPPED": c.skipped++; break;
                }
            c.notSeen += _s.notSeen.Count;
            return c;
        }

        public string Result => _s.rows.Any(r => !r.planted && r.verdict == "FAIL") ? "FAIL" : "PASS";
    }
}
