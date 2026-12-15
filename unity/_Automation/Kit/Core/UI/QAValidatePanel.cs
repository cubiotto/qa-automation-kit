using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace QA.Automation
{
    /// "Check while I play" (the Live Validator, WP-V2; revamped in WP-UX, D-059/D-060). Two modes:
    ///  - set up: Free play or a test case (by its Title), where to start from, tutorials, Start checking. A test case
    ///    with a start state ("a level played for the first time") gets the start-state offer first (F1);
    ///  - running: what to do next, the counts, Back to the game, Stop and see report, and everything checked so far,
    ///    newest first; a tap on a row shows its parameters (failed ones in red) and folds the technical details.
    /// Choices live in memory only.
    internal static class QAValidatePanel
    {
        const string Module = "panel";
        static GameObject s_setup, s_running, s_offer;
        static RectTransform s_pickList, s_rowList;
        static Text s_setupNote, s_runStatus, s_rowsHeader, s_offerText;
        static Button s_start, s_stop, s_levelButton;
        static Button[] s_fromButtons = new Button[0], s_tutButtons = new Button[0];
        static string s_scenario;                                           // null = free play
        static int s_level;                                                 // 0 = the game as it is
        static int s_lastLevel = 5;
        static ValTutorials s_tutorials = ValTutorials.AsIs;
        static int s_shownRows = -1; static string s_shownSession;
        static readonly HashSet<int> s_open = new HashSet<int>();
        static readonly HashSet<int> s_openUnlock = new HashSet<int>();
        static readonly HashSet<int> s_openRule = new HashSet<int>();                 // step 4b-e
        static bool s_subscribed;
        static readonly Dictionary<string, Image> s_pickRows = new Dictionary<string, Image>();
        // step 4b-d: the watch chips (topic id → button; "" = Everything) and the chosen list (null = everything)
        static RectTransform s_watchArea, s_watchNoteBand, s_followLabel, s_pickArea;
        static Text s_watchNote;
        static List<string> s_watch;
        static List<WatchTopic> s_topics = new List<WatchTopic>();
        static readonly Dictionary<string, Button> s_chips = new Dictionary<string, Button>();
        const float ChipRow = 96f;

        public static GameObject Build(RectTransform body)
        {
            var tab = QAUi.Child(body, "CheckTab"); QAUi.Stretch(tab);
            BuildSetup(tab);
            BuildRunning(tab);
            BuildOffer(tab);
            if (!s_subscribed) { s_subscribed = true; QAValidator.Changed += () => { if (QAPanel.IsOpen) Refresh(); }; }
            FillPicks();
            return tab.gameObject;
        }

        public static void OnShow() { if (s_pickList != null) { s_watch = QAWatch.Load(); FillPicks(); s_offer.SetActive(false); } }   // step 4b-d: qa.watch may have changed it

        // ------------------------------------------------------------------ set up
        static void BuildSetup(RectTransform tab)
        {
            var setup = QAUi.Child(tab, "Setup"); QAUi.Stretch(setup);
            s_setup = setup.gameObject;

            // step 4b-d (owner 2026-10-21): what to watch first; following a test case is optional
            var ask = QAUi.Child(setup, "Ask"); QAUi.TopBand(ask, 0, 60, 6, 6);
            QAUi.Label(ask, "<b>What to watch while you play</b>", 36, TextAnchor.MiddleLeft);
            s_watchArea = QAUi.Child(setup, "Watch"); QAUi.TopBand(s_watchArea, 64, 100);
            var watchNote = QAUi.Child(setup, "WatchNote"); QAUi.TopBand(watchNote, 170, 76, 6, 6);
            s_watchNote = QAUi.Label(watchNote, "", 27, TextAnchor.UpperLeft, QAUi.Text3); s_watchNoteBand = watchNote;
            s_followLabel = QAUi.Child(setup, "FollowLabel"); QAUi.TopBand(s_followLabel, 250, 50, 6, 6);
            // owner 2026-10-22: Check while I play is free play only (test cases are for the automatic tests on the PC)
            QAUi.Label(s_followLabel, "<b>How it works</b>", 32, TextAnchor.MiddleLeft);
            var pick = QAUi.Child(setup, "Pick"); QAUi.Stretch(pick, 0, 0, 304, 560);
            s_pickArea = pick;
            s_pickList = QAUi.Scroll(pick, 12);
            s_watch = QAWatch.Load();

            var controls = QAUi.Child(setup, "Controls"); QAUi.BottomBand(controls, 0, 550);
            var fromLabel = QAUi.Child(controls, "FromLabel"); QAUi.TopBand(fromLabel, 0, 50, 6, 6);
            QAUi.Label(fromLabel, "Start from", 30, TextAnchor.MiddleLeft, QAUi.Text3);
            var from = QAUi.Child(controls, "From"); QAUi.TopBand(from, 52, 104);
            var asIs = QAUi.Child(from, "AsIs"); QAUi.Columns(asIs, 0f, 0.42f, 12);
            var minus = QAUi.Child(from, "Minus"); QAUi.Columns(minus, 0.42f, 0.54f, 12);
            var lvl = QAUi.Child(from, "Level"); QAUi.Columns(lvl, 0.54f, 0.88f, 12);
            var plus = QAUi.Child(from, "Plus"); QAUi.Columns(plus, 0.88f, 1f, 12);
            var asIsButton = QAUi.Button(asIs, "The game as it is", QAUi.Surface2, () => { s_level = 0; Refresh(); }, 32);
            QAUi.Button(minus, "−", QAUi.Surface2, () => { s_lastLevel = Mathf.Max(1, (s_level > 0 ? s_level : s_lastLevel) - 1); s_level = s_lastLevel; Refresh(); }, 44);
            s_levelButton = QAUi.Button(lvl, "", QAUi.Surface2, () => { s_level = s_lastLevel; Refresh(); }, 32);
            QAUi.Button(plus, "+", QAUi.Surface2, () => { s_lastLevel = Mathf.Min(200, (s_level > 0 ? s_level : s_lastLevel) + 1); s_level = s_lastLevel; Refresh(); }, 44);
            s_fromButtons = new[] { asIsButton, s_levelButton };

            var tutLabel = QAUi.Child(controls, "TutLabel"); QAUi.TopBand(tutLabel, 168, 50, 6, 6);
            QAUi.Label(tutLabel, "Tutorials", 30, TextAnchor.MiddleLeft, QAUi.Text3);
            var tut = QAUi.Child(controls, "Tutorials"); QAUi.TopBand(tut, 220, 104);
            s_tutButtons = QAUi.Segmented(tut, new[] { "Keep my progress", "Mark all done", "Show them again" }, 30, i => { s_tutorials = i == 0 ? ValTutorials.AsIs : i == 1 ? ValTutorials.Done : ValTutorials.Fresh; Refresh(); });

            var note = QAUi.Child(controls, "Note"); QAUi.TopBand(note, 334, 60, 6, 6);
            s_setupNote = QAUi.Label(note, "", 28, TextAnchor.MiddleLeft, QAUi.Text3);
            var start = QAUi.Child(controls, "Start"); QAUi.BottomBand(start, 0, 140, 0, 0);
            s_start = QAUi.Button(start, "Start checking", QAUi.Go, OnStart, 46);
        }

        /// The chips: Everything, then each topic (two per row); the bands below move down to fit.
        static void FillWatch()
        {
            QAUi.Clear(s_watchArea); s_chips.Clear();
            s_topics = QAWatch.Topics();
            if (s_watch != null) { s_watch = s_watch.Where(w => s_topics.Any(t => t.id == w)).ToList(); if (s_watch.Count == 0) s_watch = null; }   // topics renamed or gone
            var ids = new List<string> { "" }; ids.AddRange(s_topics.Select(t => t.id));
            for (int i = 0; i < ids.Count; i++)
            {
                var band = QAUi.Child(s_watchArea, "Chip" + i); QAUi.TopBand(band, (i / 2) * ChipRow, ChipRow - 10);
                var cell = QAUi.Child(band, "Cell"); QAUi.Columns(cell, (i % 2) * 0.5f, (i % 2) * 0.5f + 0.5f, 12);
                var id = ids[i];
                s_chips[id] = QAUi.Button(cell, id == "" ? "Everything" : id, QAUi.Surface2, () => ToggleWatch(id), 30);
            }
            var h = ((ids.Count + 1) / 2) * ChipRow;
            QAUi.TopBand(s_watchArea, 64, h);
            QAUi.TopBand(s_watchNoteBand, 70 + h, 100, 6, 6);
            QAUi.TopBand(s_followLabel, 174 + h, 50, 6, 6);
            QAUi.Stretch(s_pickArea, 0, 0, 228 + h, 560);
        }

        /// Everything = every topic; a topic tapped from Everything starts a list with it; the last one untapped = Everything.
        static void ToggleWatch(string id)
        {
            if (id == "") s_watch = null;
            else if (s_watch == null) s_watch = new List<string> { id };
            else if (s_watch.Contains(id)) { s_watch.Remove(id); if (s_watch.Count == 0) s_watch = null; }
            else s_watch.Add(id);
            QALog.Info(Module, "watch: " + QAWatch.Words(s_watch));
            Refresh();
        }

        static string WatchNote()
        {
            if (s_watch == null) return "Every topic is checked, as before. Tap topics to watch only those.";
            return string.Join("\n", s_watch.Select(w => s_topics.FirstOrDefault(t => t.id == w)).Where(t => t != null).Take(2).Select(t => $"<b>{QAUi.Plain(t.name)}</b>: {QAUi.Plain(t.about)}")) +
                   (s_watch.Count > 2 ? $" (+{s_watch.Count - 2} more)" : "") + $"\n<color={QAUi.T3}>The rest is not checked this time.</color>";
        }

        static void FillPicks()
        {
            FillWatch();
            QAUi.Clear(s_pickList); s_pickRows.Clear();
            AddPick(null, "No test case: just play", "Play anything. What you watch is checked as it happens; the report shows everything checked.", "the game as it is, or the level below");
            s_scenario = null;
            QAUi.Rebuild(s_pickList);
        }

        static void AddPick(string id, string title, string line, string start)
        {
            var t = QAUi.Row(s_pickList, $"<b>{QAUi.Plain(title)}</b>\n<size=30><color={QAUi.T2}>{QAUi.Plain(line)}</color></size>\n<size=28><color={QAUi.T3}>Start: {QAUi.Plain(start)}</color></size>", 36, QAUi.Surface,
                () => { s_scenario = id; QALog.Info(Module, "check pick " + (id ?? "free play")); Refresh(); }, "Pick_" + (id ?? "free"));
            t.lineSpacing = 1.1f;
            s_pickRows[id ?? ""] = t.transform.parent.GetComponent<Image>();
        }

        static ScenarioSpec Picked => s_scenario == null ? null : QASpecs.Tracking?.scenarios.FirstOrDefault(s => s.id == s_scenario);

        static void OnStart()
        {
            StartWith(null);                                                   // free play only (owner 2026-10-22)
        }

        /// startState = the fixture list that sets the test case's start state up, or null (the owner's own choice).
        static void StartWith(string startState)
        {
            s_offer.SetActive(false);
            QAWatch.Save(s_watch);                                            // step 4b-d: remembered for next time
            var why = QAValidator.Start(new ValStartOptions { ScenarioId = s_scenario, FixtureLevel = startState != null ? 0 : s_level, Tutorials = startState != null ? ValTutorials.AsIs : s_tutorials, StartState = startState, Source = "panel",
                                                               Watch = s_watch == null ? null : new List<string>(s_watch) });
            QALog.Info(Module, why == null ? $"check started: {(s_scenario ?? "free play")}{(startState != null ? " · start state " + startState : "")}" : "check refused: " + why);
            Refresh();
        }

        // ------------------------------------------------------------------ start-state offer (F1, D-060)
        static void BuildOffer(RectTransform tab)
        {
            var offer = QAUi.Child(tab, "Offer"); QAUi.Stretch(offer, -24, -24, -380, -24);
            s_offer = offer.gameObject;
            QAUi.Panel(offer, new Color(0.02f, 0.03f, 0.04f, 0.92f), true);
            var card = QAUi.Child(offer, "Card"); QAUi.BottomBand(card, 40, 1020, 30, 30);
            QAUi.Panel(card, QAUi.Surface, true);
            var text = QAUi.Child(card, "Text"); QAUi.Stretch(text, 40, 40, 40, 460);
            s_offerText = QAUi.Label(text, "", 34);
            s_offerText.lineSpacing = 1.15f;
            var setUp = QAUi.Child(card, "SetUp"); QAUi.BottomBand(setUp, 300, 130, 40, 40);
            QAUi.Button(setUp, "Set it up and start", QAUi.Go, () =>
            {
                var sc = Picked;
                var level = 0;
                try { int.TryParse(QAGame.Adapter?.Driver.Snapshot()["level"]?.ToString(), out level); } catch { }
                var fixture = QAGame.Adapter?.Fixtures?.ForStartState(sc?.fixture, level);
                if (fixture == null) { s_offerText.text += $"\n\n<color={QAUi.Red}>This start can't be set up by the tool. Use Start anyway, or set it up by hand.</color>"; return; }
                StartWith(fixture);
            }, 42);
            var anyway = QAUi.Child(card, "Anyway"); QAUi.BottomBand(anyway, 160, 120, 40, 40);
            QAUi.Button(anyway, "Start anyway", QAUi.Surface2, () => StartWith(null), 38);
            var cancel = QAUi.Child(card, "Cancel"); QAUi.BottomBand(cancel, 30, 110, 260, 260);
            QAUi.Button(cancel, "Cancel", QAUi.Surface, () => s_offer.SetActive(false), 36);
            s_offer.SetActive(false);
        }

        static void ShowOffer(ScenarioSpec sc)
        {
            string level = null;
            try { level = QAGame.Adapter?.Driver.Snapshot()["level"]?.ToString(); } catch { }
            s_offerText.text = $"<b><size=44>Set up the start for you?</size></b>\n\n“{QAUi.Plain(QAPanel.ScenarioName(sc))}” needs <b>{QAUi.Plain(QAWords.StartState(sc.fixture))}</b>." +
                               (level != null ? $" Your game is on level {level}." : "") +
                               $"\n\n<color={QAUi.T2}>If you start anyway, checks that depend on it (for example “attempts must be 1”) may fail even when the game is right.</color>" +
                               $"\n\n<color={QAUi.Green}>Your real progress is saved first and put back when you Stop.</color>";
            s_offer.SetActive(true);
            s_offer.transform.SetAsLastSibling();
            QALog.Info(Module, $"start-state offer: {sc.id} needs {sc.fixture}");
        }

        // ------------------------------------------------------------------ running
        static void BuildRunning(RectTransform tab)
        {
            var running = QAUi.Child(tab, "Running"); QAUi.Stretch(running);
            s_running = running.gameObject;
            var status = QAUi.Child(running, "Status"); QAUi.TopBand(status, 0, 230);
            QAUi.Panel(status, QAUi.InfoBg, false);
            var st = QAUi.Child(status, "Text"); QAUi.Stretch(st, 34, 30, 26, 20);
            s_runStatus = QAUi.Label(st, "", 34);
            s_runStatus.lineSpacing = 1.1f;

            var buttons = QAUi.Child(running, "Buttons"); QAUi.TopBand(buttons, 246, 130);
            var back = QAUi.Child(buttons, "Back"); QAUi.Columns(back, 0f, 0.5f, 12);
            QAUi.Button(back, "Back to the game", QAUi.Primary, () => { QALog.Info(Module, "back to the game"); QAPanel.Close(); }, 36);
            var stop = QAUi.Child(buttons, "Stop"); QAUi.Columns(stop, 0.5f, 1f, 12);
            s_stop = QAUi.Button(stop, "Stop and see report", QAUi.StopRed, () => QAValidator.Stop("panel Stop button"), 36);

            var rowsLabel = QAUi.Child(running, "RowsLabel"); QAUi.TopBand(rowsLabel, 394, 56, 6, 6);
            s_rowsHeader = QAUi.Label(rowsLabel, "", 32, TextAnchor.MiddleLeft, QAUi.Text2);
            var rows = QAUi.Child(running, "Rows"); QAUi.Stretch(rows, 0, 0, 458, 0);
            s_rowList = QAUi.Scroll(rows, 10);
        }

        public static void Refresh()
        {
            if (s_setup == null) return;
            var active = QAValidator.Active;
            s_setup.SetActive(!active);
            s_running.SetActive(active);
            if (active) s_offer.SetActive(false);

            foreach (var kv in s_pickRows) kv.Value.color = kv.Key == (s_scenario ?? "") ? QAUi.InfoBg : QAUi.Surface;
            foreach (var kv in s_chips)                                      // step 4b-d: the watched topics in blue
            {
                var on = kv.Key == "" ? s_watch == null : s_watch != null && s_watch.Contains(kv.Key);
                kv.Value.GetComponent<Image>().color = on ? QAUi.Primary : QAUi.Surface2;
                QAUi.SetLabel(kv.Value, (on && kv.Key != "" ? "✓ " : "") + (kv.Key == "" ? "Everything" : kv.Key));
            }
            if (s_watchNote != null) s_watchNote.text = WatchNote();
            QAUi.Select(s_fromButtons, s_level > 0 ? 1 : 0);
            QAUi.SetLabel(s_levelButton, $"Level {(s_level > 0 ? s_level : s_lastLevel)}");
            QAUi.Select(s_tutButtons, s_tutorials == ValTutorials.AsIs ? 0 : s_tutorials == ValTutorials.Done ? 1 : 2);
            var st = QAValidator.LastSelfTest;
            s_setupNote.text = QAValidator.LastError != null ? $"<color={QAUi.Red}>{QAUi.Plain(QAValidator.LastError)}</color>" :
                $"Tool check: {(st == null ? "runs when you start" : st.Ok ? "OK" : "<color=" + QAUi.Red + ">failed</color>")} · your game progress is put back when you stop";
            s_start.interactable = !active;

            if (!active) return;
            var engine = QAValidator.Engine;
            var sb = new StringBuilder();
            var name = engine?.Scenario != null ? QAPanel.ScenarioName(engine.Scenario) : "Free play";
            if (!QAValidator.Running || engine == null)
                sb.Append($"<b>{(QAValidator.State == "fixture" ? "Setting up the start…" : QAValidator.State == "stopping" ? "Stopping…" : "Starting…")}</b>\n<color={QAUi.T2}>{QAUi.Plain(name)}</color>");
            else
            {
                var c = engine.Counts();
                var uc = QAUnlockMonitor.Engine?.Counts() ?? new ValCounts();
                var rc = QALiveResume.Counts(QAValidator.Session);                 // step 4b-d: Saved progress while you play
                uc.pass += rc.pass; uc.fail += rc.fail;
                var gc = GameRulesEngine.Count(QAValidator.Session?.rules);         // step 4b-e: Game rules while you play
                uc.pass += gc.pass; uc.fail += gc.fail;
                var steps = engine.Steps.Count;
                var cur = engine.CurrentStep;
                var stepNo = cur != null ? engine.Steps.ToList().IndexOf(cur) + 1 : steps;
                sb.Append($"<size=30><color=#B9D3FF>Live Check · {QAUi.Plain(name)}{(steps > 0 ? $" · step {stepNo} of {steps}" : "")} · {QAWords.Clock(QAValidator.Now)}</color></size>\n");
                sb.Append($"<b><size=44>{QAUi.Plain(QAPanel.NextLine(engine))}</size></b>\n");
                sb.Append($"{c.pass + c.fail + uc.pass + uc.fail} checked · <color={(c.fail + uc.fail > 0 ? QAUi.Red : QAUi.T2)}>{c.fail + uc.fail} failed</color>" + (c.unexpected > 0 ? $" · <color={QAUi.Yellow}>{c.unexpected} extra</color>" : "") +
                          $"\n<size=28><color={QAUi.T3}>Watching: {QAUi.Plain(QAWatch.Words(QAValidator.Session?.watch))}</color></size>");
            }
            s_runStatus.text = sb.ToString();
            s_stop.interactable = QAValidator.Running;
            FillRows();
        }

        static void FillRows()
        {
            var engine = QAValidator.Engine;
            var rows = engine?.Rows;
            var unlocks = QAValidator.Running ? QAUnlockMonitor.Engine?.Rows : null;   // WP-V4
            var session = QAValidator.Session?.runId;
            var resumes = QAValidator.Session?.resume ?? new List<ValResumeRow>();       // step 4b-d: Saved progress rows
            var ruleRows = QAValidator.Session?.rules ?? new List<ValRuleRow>();          // step 4b-e: Game rules rows
            var nw = QAValidator.Session?.notWatched?.Values.Sum() ?? 0;
            var shown = (rows?.Count ?? 0) * 100000 + (unlocks?.Count ?? 0) * 10 + (unlocks?.Count(u => u.verdict == "PENDING") ?? 0) + resumes.Count * 1000 + nw * 7 + ruleRows.Count * 100;
            if (rows != null && shown == s_shownRows && session == s_shownSession) return;   // rebuild only on change
            s_shownRows = shown; s_shownSession = session;
            QAUi.Clear(s_rowList);
            var n = (rows?.Count(r => !r.planted) ?? 0);
            s_rowsHeader.text = $"<b>Checked so far</b>: {QAWords.Plural(n, "event")}, {QAWords.Plural(unlocks?.Count ?? 0, "unlock")}" + (resumes.Count > 0 ? $", {QAWords.Plural(resumes.Count, "level")} come back to" : "") + (ruleRows.Count > 0 ? $", {QAWords.Plural(ruleRows.Count(x => !x.planted), "game rule")}" : "") + " · newest first · tap a row to see why";
            foreach (var r in resumes.Where(x => !x.planted).Reverse())
                QAUi.Row(s_rowList, $"<b>Saved progress</b> · <color={QAWords.VerdictHex(r.verdict)}>{QAUi.Plain(QAWords.Verdict(r.verdict))}</color>\n<size=29>{QAUi.Plain(r.says)}</size>", 32, r.verdict == "FAIL" ? QAUi.FailBg : QAUi.Surface).lineSpacing = 1.1f;
            if (nw > 0) QAUi.Row(s_rowList, $"<color={QAUi.T3}>Not watched this time: {QAUi.Plain(string.Join(", ", QAValidator.Session.notWatched.Select(kv => $"{kv.Key} ×{kv.Value}")))}</color>", 28, QAUi.Surface);
            foreach (var r in ruleRows.AsEnumerable().Reverse().Take(30))
                AddFoldRow(s_rowList, RuleHead(r), RuleDetail(r), r.verdict == "FAIL", s_openRule, r.id, "Rule_" + r.id);
            if (rows == null || rows.Count + (unlocks?.Count ?? 0) + resumes.Count + ruleRows.Count == 0) { if (nw == 0) QAUi.Row(s_rowList, "Nothing checked yet. Go back to the game and play.", 34, QAUi.Surface); return; }
            var items = rows.Select(r => (t: r.t, ev: r, u: (ValUnlockRow)null)).Concat((unlocks ?? new List<ValUnlockRow>()).Select(u => (t: u.t, ev: (ValRow)null, u))).OrderByDescending(x => x.t).ToList();
            foreach (var item in items)
            {
                if (item.u != null) { AddFoldRow(s_rowList, UnlockHead(item.u), UnlockDetail(item.u), item.u.verdict == "FAIL", s_openUnlock, item.u.id, "Unlock_" + item.u.id); continue; }
                AddFoldRow(s_rowList, EventHead(item.ev), Detail(item.ev), item.ev.verdict == "FAIL", s_open, item.ev.seq, "Row_" + item.ev.seq);
            }
            QAUi.Rebuild(s_rowList);
        }

        /// A row that opens and closes its detail below it (the open ones stay open across refreshes).
        internal static void AddFoldRow(RectTransform list, string head, string detail, bool failed, HashSet<int> open, int key, string name)
        {
            Text d = null;
            QAUi.Row(list, head, 34, failed ? QAUi.FailBg : QAUi.Surface, () =>
            {
                if (!open.Remove(key)) open.Add(key);
                d.transform.parent.gameObject.SetActive(open.Contains(key));
                QAUi.Rebuild(list);
            }, name).lineSpacing = 1.1f;
            d = QAUi.Row(list, detail, 29, QAUi.Field);
            d.lineSpacing = 1.12f;
            d.transform.parent.gameObject.SetActive(open.Contains(key));
        }

        // ------------------------------------------------------------------ the words of one row (shared with the report viewer)

        /// "game_start  Failed  0:04 · Gameplay screen" + the failed parameters, or "all 4 parameters as expected".
        internal static string EventHead(ValRow r)
        {
            var failed = r.checks.Where(k => k.verdict == "FAIL").ToList();
            var known = KnownOf(r);
            var word = known != null ? $"<color={QAUi.Yellow}><b>Known bug {QAUi.Plain(known)}</b></color>" : $"<color={QAWords.VerdictHex(r.verdict)}><b>{QAWords.Verdict(r.verdict)}</b></color>";
            var head = $"<b>{QAUi.Plain(r.@event)}</b>   {word}{(r.planted ? $"  <color=#C79BFF>planted test event</color>" : "")}" +
                       $"   <size=28><color={QAUi.T3}>{QAWords.Clock(r.t)} · {QAUi.Plain(QAWords.Screen(r.screen))}{(r.step != null ? " · step " + r.step : "")}</color></size>";
            if (failed.Count > 0) head += $"\n<size=31><color={(known != null ? QAUi.Yellow : QAUi.Red)}>" + QAUi.Plain(string.Join("; ", failed.Select(k => Says(k)).Distinct())) + (known != null ? " · a bug already proven, not new" : "") + "</color></size>";
            if (r.unexpected.Count > 0) head += $"\n<size=29><color={QAUi.Yellow}>Extra parameters (not in the expected results): {QAUi.Plain(string.Join(", ", r.unexpected))}</color></size>";
            if (failed.Count == 0 && r.unexpected.Count == 0 && r.verdict != "UNEXPECTED")
            {
                var n = r.checks.Select(k => k.param).Distinct().Count();
                head += $"\n<size=29><color={QAUi.T3}>{(n == 1 ? "its 1 parameter" : $"all {n} parameters")} as expected · tap to see what was sent and expected</color></size>";
            }
            if (r.verdict == "UNEXPECTED" && r.note != null) head += $"\n<size=29><color={QAUi.Yellow}>{QAUi.Plain(r.note)}</color></size>";
            return head;
        }

        /// "attempts sent 5, expected 1" / "context not sent, expected -1".
        internal static string Says(ValCheck k)
        {
            var absent = k.actual == null || k.actual == "(absent)" || k.actual.StartsWith("(absent");
            var expected = string.IsNullOrEmpty(k.rule) ? k.expected : RuleKinds.Expect(k.rule);   // "-1", not the rule "=-1"
            if (string.IsNullOrEmpty(expected)) expected = k.expected;
            return absent ? $"{k.param} not sent, expected {expected}" : $"{k.param} sent {k.actual}, expected {expected}";
        }

        /// The proof of one send (WP-TRUST T1): every parameter, what the game sent and what was expected, ✓ or ✗; a
        /// parameter with no rule says "not checked", an extra one "extra"; an expected parameter not sent is listed too.
        internal static List<string> SendLines(ValRow r)
        {
            var lines = new List<string>();
            var byParam = r.checks.GroupBy(k => k.param).ToDictionary(g => g.Key, g => g.ToList());
            // the event's own rule, then the test case's: "0 or 1 (this test case: 0)"
            string Expect(List<ValCheck> ks)
            {
                string W(bool scenario) => string.Join(" and ", ks.Where(k => (k.origin == "scenario") == scenario).Select(k => RuleKinds.Expect(k.rule)).Distinct());
                string a = W(false), b = W(true);
                return a.Length > 0 && b.Length > 0 ? $"{a} (this test case: {b})" : a.Length > 0 ? a : b;
            }
            foreach (var kv in r.@params)
            {
                byParam.TryGetValue(kv.Key, out var ks);
                var value = QAUi.Plain(Short(RuleEvaluator.Format(kv.Value)));
                var bad = ks?.Where(k => k.verdict == "FAIL").ToList();
                if (bad != null && bad.Count > 0) lines.Add($"<color={QAUi.Red}>✗ {QAUi.Plain(kv.Key)}: sent {value} · expected {QAUi.Plain(Expect(bad))}</color>{Known(bad)}");
                else if (r.unexpected.Contains(kv.Key)) lines.Add($"<color={QAUi.Yellow}>+ {QAUi.Plain(kv.Key)}: sent {value} · extra (not in the expected results)</color>");
                else if (ks == null || ks.Count == 0) lines.Add($"<color={QAUi.T3}>· {QAUi.Plain(kv.Key)}: sent {value} · not checked</color>");
                else lines.Add($"<color={QAUi.T2}>✓ {QAUi.Plain(kv.Key)}: sent {value} · expected {QAUi.Plain(Expect(ks))}</color>");
            }
            foreach (var g in r.checks.Where(k => !r.@params.ContainsKey(k.param)).GroupBy(k => k.param))
            {
                var bad = g.Where(k => k.verdict == "FAIL").ToList();
                lines.Add(bad.Count > 0 ? $"<color={QAUi.Red}>✗ {QAUi.Plain(g.Key)}: not sent · expected {QAUi.Plain(Expect(bad))}</color>{Known(bad)}"
                                        : $"<color={QAUi.T2}>✓ {QAUi.Plain(g.Key)}: not sent · expected {QAUi.Plain(Expect(g.ToList()))}</color>");
            }
            return lines;
        }

        /// The proven bug a failed send is (D-074, RULES R2.2): every failed check of it is that one finding; else null.
        internal static string KnownOf(ValRow r)
        {
            var ids = r.checks.Where(k => k.verdict == "FAIL").Select(k => k.known).Distinct().ToList();
            return r.verdict == "FAIL" && ids.Count == 1 && ids[0] != null ? ids[0] : null;
        }

        /// "  known bug F-026" when every failed check of the line is a proven bug (D-074, RULES R2.2).
        static string Known(List<ValCheck> bad)
        {
            var ids = bad.Select(k => k.known).Distinct().ToList();
            return ids.Count == 1 && ids[0] != null ? $"  <color={QAUi.Yellow}>known bug {QAUi.Plain(ids[0])}</color>" : "";
        }

        static string Short(string v) => string.IsNullOrEmpty(v) ? v ?? "" : v.Length == 36 && v[8] == '-' && v[13] == '-' ? v.Substring(0, 8) + "…" + v.Substring(32) : v.Length > 40 ? v.Substring(0, 37) + "…" : v;

        /// Every parameter as it was sent with what was expected (failed ones in red); the technical details folded.
        internal static string Detail(ValRow r)
        {
            var sb = new StringBuilder("<b>What the game sent, and what was expected</b>");
            foreach (var l in SendLines(r)) sb.Append("\n").Append(l);
            if (r.note != null) sb.Append($"\n<color={QAUi.T3}>{QAUi.Plain(r.note)}</color>");
            if (r.screenshot != null) sb.Append($"\n<color={QAUi.T3}>A screenshot was taken (in the report).</color>");
            sb.Append($"\n\n<size=24><color={QAUi.T3}><b>Technical details</b>");
            foreach (var k in r.checks.OrderBy(k => k.verdict == "FAIL" ? 0 : 1))
                sb.Append($"\n{QAUi.Plain(k.param)}: {k.verdict} · rule {QAUi.Plain(k.rule)} · {k.origin}: {QAUi.Plain(k.source)}{(k.row != null && (k.source == null || !k.source.Contains(k.row)) ? " · " + QAUi.Plain(k.row) : "")}");
            sb.Append($"\nevent #{r.seq}{(r.finding != null ? " · finding evidence " + QAUi.Plain(r.finding.id) : "")}</color></size>");
            return sb.ToString();
        }

        /// "Hint booster · level 3  Failed" + expected / game rule / on screen, and the reason.
        internal static string UnlockHead(ValUnlockRow u)
        {
            var head = $"<b>{QAUi.Plain(QAWords.Feature(u.feature))}</b> · level {u.level}   <color={QAWords.VerdictHex(u.verdict)}><b>{QAWords.Verdict(u.verdict)}</b></color>{(u.planted ? "  <color=#C79BFF>planted test check</color>" : "")}" +
                       $"   <size=28><color={QAUi.T3}>{QAWords.Clock(u.t)}</color></size>\n" +
                       $"<size=29><color={QAUi.T2}>expected {QAUi.Plain(u.expected)} · game rule {QAUi.Plain(u.code)} · on screen {QAUi.Plain(u.screen ?? "not shown")}</color></size>";
            if ((u.verdict == "FAIL" || u.verdict == "SKIPPED" || u.verdict == "NOT SEEN") && u.detail != null)
                head += $"\n<size=29><color={(u.verdict == "FAIL" ? QAUi.Red : QAUi.T3)}>{QAUi.Plain(QAWords.NoCode(u.detail))}</color></size>";
            return head;
        }

        /// step 4b-e: a game rule row: the rule and its verdict; the detail has the readings.
        internal static string RuleHead(ValRuleRow r) =>
            $"<b>{QAUi.Plain(r.name)}</b> · {QAUi.Plain(r.when)} · <color={QAWords.VerdictHex(r.verdict)}>{QAUi.Plain(QAWords.Verdict(r.verdict))}</color>{(r.planted ? " (planted)" : "")}";
        /// The rule's message without its head ("A hint used · Hint (GR-01): "), which the row's title already says.
        internal static string RuleSays(ValRuleRow r)
        {
            var s = r.says ?? ""; var i = s.IndexOf("): ", System.StringComparison.Ordinal);
            return i > 0 && i < 120 && i + 3 < s.Length ? char.ToUpperInvariant(s[i + 3]) + s.Substring(i + 4) : s;
        }
        internal static string RuleDetail(ValRuleRow r)
        {
            string V(int? v, string what) => !r.asked.Contains(what) ? "not asked" : v?.ToString() ?? "none";
            return $"{QAUi.Plain(RuleSays(r))}\nRule {QAUi.Plain(r.rule)}: {QAUi.Plain(r.change)} · before {r.before?.ToString() ?? "?"}\n" +
                   $"On screen {V(r.screen, "screen")}{(r.screenHow != null ? " (" + QAUi.Plain(r.screenHow) + ")" : "")} · save {V(r.save, "save")} · stored {V(r.stored, "stored")} · event {V(r.@event, "event")}";
        }

        internal static string UnlockDetail(ValUnlockRow u) =>
            $"<b>Expected</b> {QAUi.Plain(u.expected)}\n<b>Game rule</b> {QAUi.Plain(u.code)}\n<b>On screen</b> {QAUi.Plain(u.screen ?? "not shown")}" +
            (u.detail != null ? $"\n<color={QAUi.T3}>{QAUi.Plain(u.detail)}</color>" : "") +
            (u.screenshot != null ? $"\n<color={QAUi.T3}>A screenshot was taken (in the report).</color>" : "") +
            $"\n\n<size=24><color={QAUi.T3}><b>Technical details</b>\n{QAUi.Plain(u.feature)} · checkpoint {QAUi.Plain(u.checkpoint)} · {QAUi.Plain(u.row)} · {QAUi.Plain(u.source)} (unlock_flow v{u.revision})" +
            $"\ngame rule read as: {QAUi.Plain(u.codeHow)}\nscreen read as: {QAUi.Plain(u.screenHow)}{(u.finding != null ? "\nfinding evidence " + QAUi.Plain(u.finding.id) : "")}</color></size>";
    }
}
