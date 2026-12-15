using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace QA.Automation
{
    /// The QA Automation panel, opened from the Cheat Panel row or 'qa.open' (WP-05; revamped in WP-UX, D-059).
    /// Home shows the tasks as big cards; each screen has a "‹ Home" button:
    ///  - Check while I play: the Live Validator (QAValidatePanel);
    ///  - Expected results: the editor (QASpecEditorPanel);
    ///  - Reports: the reports stored on the device, newest first; a tap opens the report viewer;
    ///  - Help: the built-in guide (QAHelp);
    ///  - Advanced: diagnostics (hooks and probes), the automatic test sets (the former Run tab, hidden from Home while
    ///    the suites are paused, D-059) and whether tool self-tests are listed in Reports.
    /// Built in code, so it needs no prefab and never touches game assets. Choices live in memory only: the panel
    /// writes nothing to PlayerPrefs (idle footprint, RULES R0.8 check 3).
    public static class QAPanel
    {
        public enum Tab { Home, Check, Expected, Reports, Help, Advanced, Run }
        const string Module = "panel";

        static GameObject s_root;
        static Text s_header, s_status, s_title;
        static GameObject s_nav;
        static readonly Dictionary<Tab, GameObject> s_tabs = new Dictionary<Tab, GameObject>();
        static Tab s_tab = Tab.Home;
        static float s_nextRefresh;

        // Home
        static Text s_homeBanner, s_homeFooter;
        static Button s_homeBannerButton;

        // Run (automatic test sets, from Advanced)
        static RectTransform s_suiteList, s_testList;
        static readonly Dictionary<string, Image> s_suiteRows = new Dictionary<string, Image>();
        static readonly Dictionary<RunMode, Button> s_modeButtons = new Dictionary<RunMode, Button>();
        static Text s_modeText, s_testsHeader, s_lastText;
        static Button s_t3Button, s_startButton, s_stopButton;
        static string s_suite;
        static RunMode s_mode = RunMode.Unattended;
        static bool s_includeT3;

        // Reports + Advanced
        static RectTransform s_runList;
        static Text s_probeText;
        static Button s_selfToggle;
        static bool s_showSelf;

        /// Lines the adapters add to the diagnostics (build, environment, hook status).
        public static Func<string> StatusProvider;

        public static bool IsOpen => s_root != null && s_root.activeSelf;
        public static string SelectedSuite => s_suite;
        public static RunMode SelectedMode => s_mode;

        public static void Open() => Open(s_tab == Tab.Run || s_tab == Tab.Advanced ? Tab.Home : s_tab);

        public static void Open(Tab tab)
        {
            if (s_root == null) Build();
            s_root.SetActive(true);
            QAResultsViewer.Close();
            Show(tab);
            QALog.Info(Module, "opened on " + tab);
        }

        public static void Close()
        {
            if (s_root == null || !s_root.activeSelf) return;
            s_root.SetActive(false);
            QALog.Info(Module, "closed");
        }

        /// Starts the selected suite in the selected mode (the Start button; also used by 'qa.run' without a mode).
        public static bool StartSelected()
        {
            if (s_suite == null) { QALog.Warn(Module, "no suite selected"); return false; }
            var req = RunRequest.For(s_suite, s_mode, s_includeT3, "panel");
            QALog.Info(Module, $"Start {s_suite}: mode {ResultNames.Of(s_mode)}, tiers {string.Join(",", req.Tiers)}");
            return QARunner.Ensure().StartRun(req);
        }

        // ------------------------------------------------------------------ build
        static void Build()
        {
            var safe = QAUi.Canvas("QA.Automation.Panel", QAUi.OrderPanel, out s_root);
            var bg = QAUi.Child(safe.parent, "Background");
            bg.SetAsFirstSibling(); QAUi.Stretch(bg);
            QAUi.Panel(bg, QAUi.Ground, true);                                  // blocks taps to the game while open

            var header = QAUi.Child(safe, "Header"); QAUi.TopBand(header, 22, 130, 36, 230);
            s_header = QAUi.Label(header, "", 30);
            var status = QAUi.Child(safe, "Status"); QAUi.TopBand(status, 158, 80, 24, 24);
            QAUi.Panel(status, QAUi.PassBg, false);
            var st = QAUi.Child(status, "Text"); QAUi.Stretch(st, 26, 20, 4, 4);
            s_status = QAUi.Label(st, "", 32, TextAnchor.MiddleLeft);
            var close = QAUi.Child(safe, "Close");
            close.anchorMin = close.anchorMax = new Vector2(1, 1); close.pivot = new Vector2(1, 1);
            close.sizeDelta = new Vector2(190, 120); close.anchoredPosition = new Vector2(-24, -22);
            QAUi.Button(close, "Close", QAUi.Surface2, Close, 38);

            // "‹ Home" + the screen's title (hidden on Home)
            var nav = QAUi.Child(safe, "Nav"); QAUi.TopBand(nav, 256, 104, 24, 24);
            s_nav = nav.gameObject;
            var back = QAUi.Child(nav, "Back"); QAUi.Columns(back, 0f, 0.3f, 0);
            QAUi.Button(back, "‹ Home", QAUi.Surface2, () => Show(s_tab == Tab.Run ? Tab.Advanced : Tab.Home), 36);
            var title = QAUi.Child(nav, "Title"); QAUi.Columns(title, 0.3f, 1f, 0);
            var tt = QAUi.Child(title, "Text"); QAUi.Stretch(tt, 30, 0, 0, 0);
            s_title = QAUi.Label(tt, "", 46, TextAnchor.MiddleLeft);

            var body = QAUi.Child(safe, "Body"); QAUi.Stretch(body, 24, 24, 380, 24);
            var homeBody = QAUi.Child(safe, "HomeBody"); QAUi.Stretch(homeBody, 24, 24, 262, 24);
            s_tabs[Tab.Home] = BuildHome(homeBody);
            s_tabs[Tab.Check] = QAValidatePanel.Build(body);
            s_tabs[Tab.Expected] = QASpecEditorPanel.Build(body);
            s_tabs[Tab.Reports] = BuildReports(body);
            s_tabs[Tab.Help] = QAHelp.Build(body);
            s_tabs[Tab.Advanced] = BuildAdvanced(body);
            s_tabs[Tab.Run] = BuildRunTab(body);

            s_root.AddComponent<QAPanelTicker>();
        }

        static string Title(Tab tab)
        {
            switch (tab)
            {
                case Tab.Check: return "Check while I play";
                case Tab.Expected: return "Expected results";
                case Tab.Reports: return "Reports";
                case Tab.Help: return "Help";
                case Tab.Advanced: return "Advanced";
                case Tab.Run: return "Automatic test sets";
                default: return "";
            }
        }

        // ------------------------------------------------------------------ Home
        static GameObject BuildHome(RectTransform body)
        {
            var tab = QAUi.Child(body, "HomeTab"); QAUi.Stretch(tab);

            var banner = QAUi.Child(tab, "Running"); QAUi.TopBand(banner, 0, 230);
            s_homeBannerButton = QAUi.CardButton(banner, "", "", () => { if (QAValidator.Active) Close(); }, QAUi.InfoBg);
            s_homeBanner = banner.GetComponentInChildren<Text>();

            var grid = QAUi.Child(tab, "Cards"); QAUi.TopBand(grid, 250, 760);
            AddCard(grid, 0, 0, "Check while I play", "Play the game; tracking and unlocks are checked as they happen", () => Show(Tab.Check));
            AddCard(grid, 1, 0, "Expected results", "See or change what the game should do", () => Show(Tab.Expected));
            AddCard(grid, 0, 1, "Reports", "Your checks, newest first", () => Show(Tab.Reports));
            AddCard(grid, 1, 1, "Help", "How to use this tool, and what the words mean", () => Show(Tab.Help));

            var footer = QAUi.Child(tab, "Footer"); QAUi.BottomBand(footer, 0, 110);
            var ft = QAUi.Child(footer, "Text"); QAUi.Columns(ft, 0f, 0.68f, 0);
            s_homeFooter = QAUi.Label(ft, "", 30, TextAnchor.MiddleLeft, QAUi.Text3);
            var adv = QAUi.Child(footer, "Advanced"); QAUi.Columns(adv, 0.68f, 1f, 0);
            QAUi.Button(adv, "Advanced", QAUi.Surface2, () => Show(Tab.Advanced), 34);
            return tab.gameObject;
        }

        static void AddCard(RectTransform grid, int col, int row, string title, string sub, UnityEngine.Events.UnityAction onClick)
        {
            var c = QAUi.Child(grid, "Card_" + title.Replace(' ', '_'));
            c.anchorMin = new Vector2(col * 0.5f, 1 - (row + 1) * 0.5f); c.anchorMax = new Vector2((col + 1) * 0.5f, 1 - row * 0.5f);
            c.offsetMin = new Vector2(col == 0 ? 0 : 12, row == 0 ? 12 : 0); c.offsetMax = new Vector2(col == 0 ? -12 : 0, row == 0 ? 0 : -12);
            QAUi.CardButton(c, title, sub, onClick);
        }

        static void RefreshHome()
        {
            var active = QAValidator.Active;
            s_homeBannerButton.gameObject.SetActive(active);
            if (active)
            {
                var e = QAValidator.Engine;
                var name = e?.Scenario != null ? ScenarioName(e.Scenario) : "Free play";
                var c = e?.Counts() ?? new ValCounts();
                s_homeBanner.text = $"<size=32><color=#B9D3FF>A Live Check is running · {QAUi.Plain(name)}</color></size>\n<b>{QAUi.Plain(NextLine(e))}</b>\n" +
                                    $"<size=30><color=#B9D3FF>{c.pass + c.fail} checked · {c.fail} failed · tap to go back to the game</color></size>";
            }
            var grid = s_tabs[Tab.Home].transform.Find("Cards") as RectTransform;
            QAUi.TopBand(grid, active ? 250 : 0, 760);
            s_homeFooter.text = "Expected results: " + QAWords.Origin("tracking_plan").Split('·')[0].Trim().ToLowerInvariant();
        }

        /// The test case's title, else its id.
        internal static string ScenarioName(ScenarioSpec s) => s == null ? "Free play" : QAWords.CaseName(s.id, s.title);

        /// "Next: Win the level" for the bar, the home banner and the Check screen.
        internal static string NextLine(ValidationEngine e)
        {
            if (e == null) return "Starting…";
            if (e.Scenario == null) return QAValidator.Session?.watch == null ? "Play the game: every event is checked" : "Play the game: watching " + QAWatch.Words(QAValidator.Session.watch);   // step 4b-d
            var cur = e.CurrentStep;
            return cur == null ? "All steps done: tap Stop for the report" : "Next: " + QAWords.Step(cur.action);
        }

        // ------------------------------------------------------------------ Reports
        static GameObject BuildReports(RectTransform body)
        {
            var tab = QAUi.Child(body, "ReportsTab"); QAUi.Stretch(tab);
            var label = QAUi.Child(tab, "Label"); QAUi.TopBand(label, 0, 56, 6, 6);
            QAUi.Label(label, "On this phone, newest first · the last 20 are kept", 30, TextAnchor.MiddleLeft, QAUi.Text3);
            var list = QAUi.Child(tab, "Runs"); QAUi.Stretch(list, 0, 0, 66, 0);
            s_runList = QAUi.Scroll(list, 14);
            return tab.gameObject;
        }

        static void FillRuns()
        {
            QAUi.Clear(s_runList);
            var root = Path.Combine(RunJournal.Folder, "Runs");
            var dirs = Directory.Exists(root) ? Directory.GetDirectories(root).OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToList() : new List<string>();
            var shown = 0;
            foreach (var dir in dirs)
            {
                var d = dir;
                var info = RunInfo.Read(dir);
                if (info.Suite == "SELF" && !s_showSelf) continue;
                shown++;
                QAUi.Row(s_runList, $"<color={QAWords.VerdictHex(info.Result)}><b>{QAWords.Verdict(info.Result)}</b></color>   <b>{QAUi.Plain(QAWords.ReportKind(info.Suite))}</b>   <color={QAUi.T3}>{QAUi.Plain(info.When)}</color>\n<size=31><color={QAUi.T2}>{QAUi.Plain(info.Line)}</color></size>",
                    36, info.Result == "FAIL" ? QAUi.FailBg : QAUi.Surface, () => { QALog.Info(Module, "open report " + Path.GetFileName(d)); Close(); QAResultsViewer.Open(d); }, "Run_" + Path.GetFileName(dir));
            }
            if (shown == 0) QAUi.Row(s_runList, "No reports yet. Use Check while I play, then Stop: the report appears here.", 34, QAUi.Surface);
            QAUi.Rebuild(s_runList);
        }

        // ------------------------------------------------------------------ Advanced
        static GameObject BuildAdvanced(RectTransform body)
        {
            var tab = QAUi.Child(body, "AdvancedTab"); QAUi.Stretch(tab);
            var buttons = QAUi.Child(tab, "Buttons"); QAUi.TopBand(buttons, 0, 120);
            var run = QAUi.Child(buttons, "Run"); QAUi.Columns(run, 0f, 0.5f, 12);
            QAUi.Button(run, "Automatic test sets", QAUi.Surface2, () => Show(Tab.Run), 34);
            var self = QAUi.Child(buttons, "Self"); QAUi.Columns(self, 0.5f, 1f, 12);
            s_selfToggle = QAUi.Button(self, "", QAUi.Surface2, () => { s_showSelf = !s_showSelf; Refresh(); }, 30);
            var list = QAUi.Child(tab, "Diagnostics"); QAUi.Stretch(list, 0, 0, 140, 0);
            var content = QAUi.Scroll(list, 8);
            s_probeText = QAUi.Row(content, "", 26, QAUi.Surface);
            return tab.gameObject;
        }

        static string ProbesText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("<b>Diagnostics</b> (for developers)");
            sb.AppendLine($"{Application.identifier} {Application.version} · Unity {Application.unityVersion} · {SystemInfo.deviceModel}{(DeviceFacts.IsEmulator(out _) ? " (emulator)" : "")}");
            if (StatusProvider != null) { try { sb.AppendLine(StatusProvider()); } catch (Exception e) { sb.AppendLine("status error: " + e.Message); } }
            sb.AppendLine(QAProbes.Summary());
            sb.AppendLine($"Cheat Panel entry: {(QACheatPanelEntry.Injected ? QACheatPanelEntry.Where : "missing: " + QACheatPanelEntry.LastError)}");
            sb.AppendLine($"Screen: {QAUi.Plain(QAScreens.Current())}");
            sb.AppendLine($"Screen sleep: {QAKeepAwake.Describe(Screen.sleepTimeout)}{(QAKeepAwake.Active ? " (kept awake by the run)" : "")}");
            foreach (var n in SpecSchema.Names) sb.AppendLine($"Spec {n}: {SpecStore.Origin(n)} ({SpecStore.BaseState(n)})");
            if (QAAssist.PendingTest != null) sb.AppendLine($"<b>Human step needed ({QAAssist.PendingTest}):</b> {QAUi.Plain(QAAssist.Instruction)}");
            sb.AppendLine();
            sb.AppendLine($"<b>Tracking events captured: {QAProbes.Events.Count}</b>");
            foreach (var e in QAProbes.Events.Last(12).Reverse()) sb.AppendLine($"#{e.Seq} [{e.Agent}] {e.Name} {QAUi.Plain(Trim(e.ParamsText(), 90))}");
            sb.AppendLine();
            sb.AppendLine($"<b>Ad events captured: {QAProbes.Ads.Count}</b>");
            foreach (var a in QAProbes.Ads.Last(6).Reverse()) sb.AppendLine($"#{a.Seq} {QAUi.Plain(a.ToString())}");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ Run (automatic test sets)
        static GameObject BuildRunTab(RectTransform body)
        {
            var tab = QAUi.Child(body, "RunTab"); QAUi.Stretch(tab);

            var suitesLabel = QAUi.Child(tab, "SuitesLabel"); QAUi.TopBand(suitesLabel, 0, 50, 6, 6);
            QAUi.Label(suitesLabel, "<b>Test sets in this build</b>  (tap one)", 28, TextAnchor.MiddleLeft, QAUi.Text2);
            var suites = QAUi.Child(tab, "Suites"); QAUi.TopBand(suites, 55, 330);
            s_suiteList = QAUi.Scroll(suites, 8);

            var testsLabel = QAUi.Child(tab, "TestsLabel"); QAUi.TopBand(testsLabel, 400, 50, 6, 6);
            s_testsHeader = QAUi.Label(testsLabel, "", 28, TextAnchor.MiddleLeft, QAUi.Text2);
            var tests = QAUi.Child(tab, "Tests"); QAUi.Stretch(tests, 0, 0, 455, 600);
            s_testList = QAUi.Scroll(tests, 4);

            var controls = QAUi.Child(tab, "Controls"); QAUi.BottomBand(controls, 0, 590);
            var modes = QAUi.Child(controls, "Modes"); QAUi.TopBand(modes, 10, 110);
            var all = (RunMode[])Enum.GetValues(typeof(RunMode));
            for (int i = 0; i < all.Length; i++)
            {
                var m = all[i];
                var b = QAUi.Child(modes, "Mode_" + m); QAUi.Columns(b, i / (float)all.Length, (i + 1) / (float)all.Length, 12);
                s_modeButtons[m] = QAUi.Button(b, ModeName(m), QAUi.Surface2, () => { s_mode = m; QALog.Info(Module, "mode " + ResultNames.Of(m)); Refresh(); }, 32);
            }
            var modeText = QAUi.Child(controls, "ModeText"); QAUi.TopBand(modeText, 125, 80, 10, 10);
            s_modeText = QAUi.Label(modeText, "", 26, TextAnchor.MiddleLeft, QAUi.Text2);

            var t3 = QAUi.Child(controls, "T3"); QAUi.TopBand(t3, 210, 100, 6, 6);
            s_t3Button = QAUi.Button(t3, "", QAUi.Surface2, () => { s_includeT3 = !s_includeT3; QALog.Info(Module, "include T3 " + s_includeT3); Refresh(); }, 28);

            var run = QAUi.Child(controls, "RunButtons"); QAUi.TopBand(run, 320, 150);
            var start = QAUi.Child(run, "Start"); QAUi.Columns(start, 0f, 0.66f, 12);
            s_startButton = QAUi.Button(start, "Start", QAUi.Go, () => StartSelected(), 44);
            var stop = QAUi.Child(run, "Stop"); QAUi.Columns(stop, 0.66f, 1f, 12);
            s_stopButton = QAUi.Button(stop, "Stop", QAUi.StopRed, () => QARunner.Instance?.Stop("panel Stop button"), 40);

            var last = QAUi.Child(controls, "Last"); QAUi.TopBand(last, 480, 105, 10, 10);
            s_lastText = QAUi.Label(last, "", 26, TextAnchor.UpperLeft);

            FillSuites();
            return tab.gameObject;
        }

        static string ModeName(RunMode m) => m == RunMode.Unattended ? "Hands-off" : m == RunMode.Assisted ? "I'll help" : "Hands-off + screenshots";

        static void FillSuites()
        {
            QAUi.Clear(s_suiteList); s_suiteRows.Clear();
            var tests = TestRegistry.Discover();
            var suites = TestRegistry.Suites();
            if (s_suite == null || !suites.Contains(s_suite)) s_suite = suites.Contains("CONTRACT") ? "CONTRACT" : suites.FirstOrDefault();
            foreach (var suite in suites)
            {
                var mine = tests.Where(d => d.Suite == suite).ToList();
                var auto = mine.Count(d => d.Tier == Tier.T1); var you = mine.Count(d => d.Tier == Tier.T2); var pc = mine.Count(d => d.Tier == Tier.T3);
                var s = suite;
                var text = QAUi.Row(s_suiteList, $"<b>{QAUi.Plain(QAWords.ReportKind(suite))}</b>  <size=26>{mine.Count} test(s) · {auto} automatic{(you > 0 ? $" · {you} need you" : "")}{(pc > 0 ? $" · {pc} need a PC" : "")}</size>", 32, QAUi.Surface,
                    () => { s_suite = s; QALog.Info(Module, "suite " + s); Refresh(); FillTests(); }, "Suite_" + suite);
                s_suiteRows[suite] = text.transform.parent.GetComponent<Image>();
            }
            FillTests();
        }

        static void FillTests()
        {
            QAUi.Clear(s_testList);
            var mine = TestRegistry.Discover().Where(d => d.Suite == s_suite).ToList();
            s_testsHeader.text = s_suite == null ? "<b>No tests in this build</b>" : $"<b>Tests in {QAUi.Plain(QAWords.ReportKind(s_suite))}</b> ({mine.Count})";
            foreach (var d in mine)
            {
                var extra = (d.ExpectedResult != null ? $"  <color={QAUi.T3}>tool self-check</color>" : "") + (d.KnownIssue != null ? $"  <color={QAUi.Yellow}>known bug {d.KnownIssue}</color>" : "");
                QAUi.Row(s_testList, $"<b>{QAUi.Plain(d.Title)}</b>{extra}\n<size=22><color={QAUi.T3}>{d.Id} · {(d.Tier == Tier.T1 ? "automatic" : d.Tier == Tier.T2 ? "needs you" : "needs a PC")}</color></size>", 26, QAUi.Surface2);
            }
            QAUi.Rebuild(s_testList);
        }

        // ------------------------------------------------------------------ refresh
        static void Show(Tab tab)
        {
            s_tab = tab;
            foreach (var kv in s_tabs) kv.Value.SetActive(kv.Key == tab);
            s_nav.SetActive(tab != Tab.Home);
            QAUi.SetLabel(s_nav.GetComponentInChildren<Button>(), tab == Tab.Run ? "‹ Advanced" : "‹ Home");
            s_title.text = Title(tab);
            if (tab == Tab.Reports) FillRuns();
            if (tab == Tab.Expected) QASpecEditorPanel.OnShow();
            if (tab == Tab.Check) QAValidatePanel.OnShow();
            Refresh();
        }

        internal static void Tick()
        {
            if (!IsOpen || Time.realtimeSinceStartup < s_nextRefresh) return;
            s_nextRefresh = Time.realtimeSinceStartup + 0.5f;
            Refresh();
        }

        static void Refresh()
        {
            if (s_root == null) return;
            s_header.text = $"<b><size=54>QA Automation</size></b>\n<color={QAUi.T3}>{QAUi.Plain(Application.productName)} {Application.version} · {QAUi.Plain(SystemInfo.deviceModel)}{(DeviceFacts.IsEmulator(out _) ? " · emulator" : "")}</color>";
            s_status.text = StatusLine();

            var runner = QARunner.Instance;
            var busy = runner != null && runner.State != RunState.Idle;
            switch (s_tab)
            {
                case Tab.Home: RefreshHome(); break;
                case Tab.Check: QAValidatePanel.Refresh(); break;
                case Tab.Advanced:
                    s_probeText.text = ProbesText();
                    QAUi.SetLabel(s_selfToggle, s_showSelf ? "Tool self-tests in Reports: shown" : "Tool self-tests in Reports: hidden");
                    break;
                case Tab.Run:
                    foreach (var kv in s_suiteRows) kv.Value.color = kv.Key == s_suite ? QAUi.InfoBg : QAUi.Surface;
                    foreach (var kv in s_modeButtons) kv.Value.GetComponent<Image>().color = kv.Key == s_mode ? QAUi.Primary : QAUi.Surface2;
                    var tiers = RunRequest.For(s_suite, s_mode, s_includeT3).Tiers;
                    s_modeText.text = $"{RunRequest.Describe(s_mode)}  Runs: {string.Join(" + ", tiers)}.";
                    QAUi.SetLabel(s_t3Button, s_includeT3 ? "Tests that need a PC: included" : "Tests that need a PC: left out");
                    s_t3Button.GetComponent<Image>().color = s_includeT3 ? QAUi.Primary : QAUi.Surface2;
                    s_startButton.interactable = !busy && s_suite != null;
                    QAUi.SetLabel(s_startButton, busy ? "Running..." : s_suite == null ? "Start" : "Start " + QAWords.ReportKind(s_suite));
                    s_stopButton.interactable = busy && runner.State != RunState.Stopping;
                    s_lastText.text = LastLine(runner, busy);
                    break;
            }
        }

        /// "● Ready · the game is on level 3", or what is missing, in plain words.
        static string StatusLine()
        {
            string level = null;
            try { if (QAGame.Ready) level = QAGame.Adapter.Driver.Snapshot()["level"]?.ToString(); } catch { }
            if (!QAGame.Ready) return $"<color={QAUi.Yellow}>●</color>  Starting up: the game isn't ready yet";
            if (QAValidator.Active) return $"<color=#7FB0FF>●</color>  Live Check running{(level != null ? " · the game is on level " + level : "")}";
            return $"<color=#3FCB78>●</color>  Ready{(level != null ? " · the game is on level " + level : "")}";
        }

        static string LastLine(QARunner runner, bool busy)
        {
            if (busy && runner.Current != null)
                return $"<b>Running {QAUi.Plain(QAWords.ReportKind(runner.Current.suite))}</b>: {runner.Current.tests.Count}/{runner.PlannedCount} done · {runner.CurrentTest?.Id ?? "preparing"}";
            var root = Path.Combine(RunJournal.Folder, "Runs");
            var latest = Directory.Exists(root) ? Directory.GetDirectories(root).Where(d => RunInfo.SuiteOf(d) == (s_suite ?? "").ToLowerInvariant())
                .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).FirstOrDefault() : null;
            if (latest == null) return $"No {QAUi.Plain(QAWords.ReportKind(s_suite))} report on this phone yet.";
            var info = RunInfo.Read(latest);
            return $"Last: <color={QAWords.VerdictHex(info.Result)}><b>{QAWords.Verdict(info.Result)}</b></color> · {QAUi.Plain(info.When)}\n<size=24>{QAUi.Plain(info.Line)}  (open it in Reports)</size>";
        }

        static string Trim(string s, int n) => s.Length <= n ? s : s.Substring(0, n) + "...";
    }

    /// The headline of a stored report, read from its report.json (cached by file time), in plain words.
    internal sealed class RunInfo
    {
        public string Suite = "?", Result = "INCOMPLETE", When = "", Line = "";
        static readonly Dictionary<string, (DateTime at, RunInfo info)> s_cache = new Dictionary<string, (DateTime, RunInfo)>();

        /// runId = yyyyMMdd-HHmmss_<suite>_<version> (RULES R3.3)
        public static string SuiteOf(string dir) { var p = Path.GetFileName(dir).Split('_'); return p.Length >= 2 ? p[1] : ""; }

        public static RunInfo Read(string dir)
        {
            var path = Path.Combine(dir, "report.json");
            var at = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            if (s_cache.TryGetValue(dir, out var c) && c.at == at) return c.info;
            var name = Path.GetFileName(dir);
            var info = new RunInfo { Suite = SuiteOf(dir).ToUpperInvariant(), When = QAWords.When(name) };
            if (at == DateTime.MinValue)
                { var running = QAValidator.Active && QAValidator.Session?.runId == name; if (running) info.Result = "RUNNING"; info.Line = running ? "In progress: this Live Check is running now" : "Closed before Stop. Open the game again to finish it."; }
            else
            {
                try
                {
                    var j = JObject.Parse(File.ReadAllText(path));
                    info.Result = (string)j["run"]["result"];
                    info.Suite = (string)j["run"]["suite"];
                    var k = j["counts"];
                    if ((string)j["reportType"] == "validation")
                    {
                        var sc = j["module"]?["scenario"] as JObject;
                        var what = sc == null ? "Free play" : QAWords.CaseName((string)sc["id"], (string)sc["title"]);
                        var fail = (int?)k["fail"] ?? 0;
                        var nothing = fail == 0 && ((int?)k["pass"] ?? 0) == 0;   // judged nothing: not "Passed" (step 4)
                        if (nothing && info.Result == "PASS") info.Result = "SKIPPED";
                        info.Line = $"{what} · {QAWords.Plural((int?)k["events"] ?? 0, "event")} · {(nothing ? "nothing checked" : fail == 0 ? "no problems" : QAWords.Plural(fail, "problem"))}";
                        s_cache[dir] = (at, info);
                        return info;
                    }
                    var tests = ((JArray)j["tests"]).Count;
                    var failed = (int?)k["fail"] ?? 0;
                    var known = (int?)k["known"] ?? 0;                 // proven bugs (D-074): not "all passed", not failures
                    var reason = j["run"]["abortReason"]?.Type == JTokenType.String ? (string)j["run"]["abortReason"] : null;
                    var ok = known > 0 ? $"{QAWords.Plural(known, "known bug")}, the rest passed" : "all passed";
                    info.Line = reason != null ? "Stopped: " + reason : $"{QAWords.Plural(tests, "test")} · {(failed == 0 ? (info.Result == "PASS" ? ok : "see the report") : QAWords.Plural(failed, "failed", "failed") + (known > 0 ? $" · {QAWords.Plural(known, "known bug")}" : ""))}";
                }
                catch (Exception e) { info.Result = "FAIL"; info.Line = "The report can't be read: " + e.Message; }
            }
            s_cache[dir] = (at, info);
            return info;
        }
    }

    public sealed class QAPanelTicker : MonoBehaviour { void Update() => QAPanel.Tick(); }
}
