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
    /// On-device report viewer (WP-05; revamped in WP-UX, D-059). It reads the run's report.json and summary.md from
    /// disk, so it shows past runs and runs from before a relaunch the same way. A Live Check report reads like the
    /// approved mockup: the result in words, the counts as tiles, warnings, the problems first, then the tracking events
    /// (one row per event, the failed parameter in red), the feature unlocks with their reasons, what wasn't checked
    /// this time, and the technical details folded at the end. Share / Copy text send the summary text.
    public static class QAResultsViewer
    {
        const string Module = "viewer";

        /// A test-case step in a word (WP-UX step 7, found on BlueStacks 2026-10-06): a step closed only because the
        /// session ended is not "Done". ValidationEngine.Close marks every step done at the end; closedHow says why.
        public static (string word, string color) StepWord(ValStep s)
        {
            if (s.checks.Any(k => k.verdict == "FAIL")) return ("Failed", QAUi.Red);
            var how = s.closedHow ?? "";
            if (s.status != "done" || how.StartsWith("not reached", StringComparison.Ordinal)) return ("Not reached", QAUi.T3);
            if (how == "the session ended") return ("Not finished", QAUi.T3);
            if (how.StartsWith("skipped", StringComparison.Ordinal) || how == "Next tapped") return ("Skipped", QAUi.T3);   // the bar's Skip step
            return ("Done", QAUi.Green);
        }

        static GameObject s_root;
        static Image s_banner;
        static Text s_title, s_sub, s_status;
        static RectTransform s_content;
        static GameObject s_imageLayer;
        static RawImage s_image;
        static AspectRatioFitter s_imageFit;
        static Text s_imageCaption;
        static Texture2D s_texture;
        static string s_folder, s_summary, s_runId;
        static readonly HashSet<int> s_open = new HashSet<int>(), s_openUnlock = new HashSet<int>();

        public static bool IsOpen => s_root != null && s_root.activeSelf;
        public static string OpenFolder => IsOpen ? s_folder : null;

        public static void Open(string runFolder)
        {
            if (s_root == null) Build();
            s_root.SetActive(true);
            Load(runFolder);
        }

        public static void Close()
        {
            if (s_root == null || !s_root.activeSelf) return;
            CloseImage();
            s_root.SetActive(false);
            QALog.Info(Module, "closed");
        }

        static void Build()
        {
            var safe = QAUi.Canvas("QA.Automation.Viewer", QAUi.OrderViewer, out s_root);
            var bg = QAUi.Child(safe.parent, "Background");                  // behind the safe area, full screen
            bg.SetAsFirstSibling(); QAUi.Stretch(bg);
            QAUi.Panel(bg, QAUi.Ground, true);

            var banner = QAUi.Child(safe, "Banner"); QAUi.TopBand(banner, 0, 220);
            s_banner = QAUi.Panel(banner, QAUi.Surface2, false);
            var title = QAUi.Child(banner, "Title"); QAUi.TopBand(title, 26, 90, 36, 36);
            s_title = QAUi.Label(title, "", 52, TextAnchor.MiddleLeft);
            var sub = QAUi.Child(banner, "Sub"); QAUi.TopBand(sub, 120, 84, 36, 36);
            s_sub = QAUi.Label(sub, "", 30, TextAnchor.UpperLeft);

            var bar = QAUi.Child(safe, "Buttons"); QAUi.TopBand(bar, 236, 110, 18, 18);
            var back = QAUi.Child(bar, "Back"); QAUi.Columns(back, 0f, 0.33f, 14);
            QAUi.Button(back, "‹ Reports", QAUi.Surface2, () => { Close(); QAPanel.Open(QAPanel.Tab.Reports); }, 34);
            var share = QAUi.Child(bar, "Share"); QAUi.Columns(share, 0.33f, 0.66f, 14);
            QAUi.Button(share, "Share", QAUi.Primary, Share, 34);
            var copy = QAUi.Child(bar, "Copy"); QAUi.Columns(copy, 0.66f, 1f, 14);
            QAUi.Button(copy, "Copy text", QAUi.Surface2, () => { if (s_summary != null) { QAShare.Copy(s_summary); s_status.text = QAShare.LastResult; } }, 34);

            var status = QAUi.Child(safe, "Status"); QAUi.TopBand(status, 352, 46, 26, 26);
            s_status = QAUi.Label(status, "", 26, TextAnchor.MiddleLeft, QAUi.Text3);

            var scroll = QAUi.Child(safe, "Scroll"); QAUi.Stretch(scroll, 14, 14, 404, 14);
            s_content = QAUi.Scroll(scroll, 14);

            // full-screen screenshot layer; tap anywhere to close
            var layer = QAUi.Child(s_root.transform, "Image");
            QAUi.Stretch(layer);
            s_imageLayer = layer.gameObject;
            var layerBg = QAUi.Panel(layer, Color.black, true);
            var closeBtn = layer.gameObject.AddComponent<Button>(); closeBtn.targetGraphic = layerBg; closeBtn.onClick.AddListener(CloseImage);
            // the picture sits in a framed box with margins, so it can't be mistaken for the live game
            var frame = QAUi.Child(layer, "Frame"); QAUi.Stretch(frame, 60, 60, 150, 90);
            var img = QAUi.Child(frame, "Picture");
            var border = QAUi.Child(img, "Border"); QAUi.Stretch(border, -6, -6, -6, -6);
            QAUi.Panel(border, QAUi.Amber, false);
            var picture = QAUi.Child(img, "Pixels"); QAUi.Stretch(picture);
            s_image = picture.gameObject.AddComponent<RawImage>(); s_image.raycastTarget = false;
            s_imageFit = img.gameObject.AddComponent<AspectRatioFitter>(); s_imageFit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            var cap = QAUi.Child(layer, "Caption"); QAUi.TopBand(cap, 30, 80, 30, 30);
            s_imageCaption = QAUi.Label(cap, "", 28, TextAnchor.MiddleCenter);
            s_imageLayer.SetActive(false);
        }

        static void Load(string folder)
        {
            s_folder = folder;
            QAUi.Clear(s_content);
            s_open.Clear(); s_openUnlock.Clear();
            s_status.text = "";
            s_summary = null;
            var reportPath = Path.Combine(folder, "report.json");
            var summaryPath = Path.Combine(folder, "summary.md");
            s_runId = Path.GetFileName(folder.TrimEnd('/', '\\'));
            if (!File.Exists(reportPath))
            {
                SetBanner($"{QAWords.ReportKind(RunInfo.SuiteOf(folder).ToUpperInvariant())}: not finished", $"{QAWords.When(s_runId)} · closed before Stop. Open the game again to finish it.", "INCOMPLETE");
                QAUi.Row(s_content, "Nothing to show yet: this check didn't end with Stop.", 34, QAUi.Surface);
                Fold("Technical details", "Files in the folder:\n" + string.Join("\n", Directory.Exists(folder) ? Directory.GetFiles(folder).Select(Path.GetFileName) : new string[0]));
                return;
            }

            JObject report;
            try { report = JObject.Parse(File.ReadAllText(reportPath)); }
            catch (Exception e) { SetBanner("This report can't be read", e.Message, "FAIL"); QALog.Warn(Module, "unreadable report " + reportPath + ": " + e.Message); return; }
            s_summary = File.Exists(summaryPath) ? File.ReadAllText(summaryPath) : null;

            var run = (JObject)report["run"];
            var result = (string)run["result"];
            if ((string)report["reportType"] == "validation") AddValidation(report, run);
            else AddSuite(report, run);
            AddTechnical(report, folder);

            QAUi.Rebuild(s_content);
            ((RectTransform)s_content).anchoredPosition = Vector2.zero;
            QALog.Info(Module, $"showing {s_runId}: {result}, counts {report["counts"]?.ToString(Newtonsoft.Json.Formatting.None)}");
        }

        static void SetBanner(string title, string sub, string result)
        {
            s_banner.color = result == "PASS" ? QAUi.Go : result == "FAIL" ? QAUi.StopRed : result == "INCOMPLETE" || result == "ABORTED" || result == "KNOWN" ? QAUi.WarnBg : QAUi.Surface2;
            s_title.text = QAUi.Plain(title);
            s_sub.text = QAUi.Plain(sub);
        }

        static string Started(JObject run)
        {
            var s = (string)run["startedUtc"];
            return DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var d)
                ? d.ToLocalTime().ToString("d MMM yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture) : QAWords.When(s_runId);
        }

        // ------------------------------------------------------------------ a Live Check (REPORT_FORMATS section 10)
        static void AddValidation(JObject report, JObject run)
        {
            var m = report["module"] as JObject ?? new JObject();
            var rows = (m["tracking"] as JArray ?? new JArray()).ToObject<List<ValRow>>().Where(r => !r.planted).ToList();
            var steps = (m["steps"] as JArray ?? new JArray()).ToObject<List<ValStep>>();
            var unlocks = (m["unlocks"] as JArray ?? new JArray()).ToObject<List<ValUnlockRow>>().Where(u => !u.planted).ToList();
            var sc = m["scenario"] as JObject;
            var name = sc == null ? "Free play" : QAWords.CaseName((string)sc["id"], (string)sc["title"]);

            var failedChecks = rows.SelectMany(r => r.checks.Where(k => k.verdict == "FAIL").Select(k => (r, k))).ToList();
            var stepFails = steps.SelectMany(st => st.checks.Where(k => k.verdict == "FAIL").Select(k => (st, k))).ToList();
            var unlockFails = unlocks.Where(u => u.verdict == "FAIL").ToList();
            // step 4b-d: Saved progress rows count; the watch list decides which sections show
            var resumeRows = (m["resume"] as JArray ?? new JArray()).OfType<JObject>().Where(x => !((bool?)x["planted"] ?? false)).ToList();
            var resumePass = resumeRows.Count(x => (string)x["verdict"] == "PASS"); var resumeFail = resumeRows.Count(x => (string)x["verdict"] == "FAIL");
            // step 4b-e: Game rules rows count too
            var ruleRows = (m["rules"] as JArray ?? new JArray()).ToObject<List<ValRuleRow>>().Where(x => !x.planted).ToList();
            resumePass += ruleRows.Count(x => x.verdict == "PASS"); resumeFail += ruleRows.Count(x => x.verdict == "FAIL");
            var watchList = (m["watch"] as JArray)?.Select(w => (string)w).ToList();
            var watchesEvents = watchList == null || watchList.Any(w => w != QAWatch.Unlocks && w != QAWatch.SavedProgress && w != QAWatch.GameRules);
            var problems = failedChecks.Count + stepFails.Count + unlockFails.Count + resumeFail;
            var result = (string)run["result"];
            // step 10 note (seen 2026-10-07, fixed in step 4): a check that judged nothing is not "no problems"
            var judged = rows.Sum(r => r.checks.Count(k => k.verdict == "PASS" || k.verdict == "FAIL")) + steps.Sum(s => s.checks.Count) + unlocks.Count(u => u.verdict == "PASS" || u.verdict == "FAIL") + resumeRows.Count + ruleRows.Count(x => x.verdict == "PASS" || x.verdict == "FAIL");
            if (problems == 0 && judged == 0 && result == "PASS") result = "SKIPPED";
            SetBanner($"Live Check: {(problems == 0 ? (result == "PASS" ? "no problems" : result == "SKIPPED" ? "nothing checked" : QAWords.Verdict(result).ToLowerInvariant()) : QAWords.Plural(problems, "problem"))}",
                      $"{name} · {Started(run)} · {QAWords.Duration((double?)run["durationSec"] ?? 0)}", problems > 0 ? "FAIL" : result);

            var all = rows.SelectMany(r => r.checks).Concat(steps.SelectMany(s => s.checks)).ToList();
            var notSeen = (m["notSeen"] as JArray ?? new JArray()).Concat(m["unlocksNotSeen"] as JArray ?? new JArray()).ToList();
            Tiles(((all.Count(k => k.verdict == "PASS") + resumePass).ToString(), "passed", QAUi.PassBg), ((all.Count(k => k.verdict == "FAIL") + resumeFail).ToString(), "failed", all.Any(k => k.verdict == "FAIL") || resumeFail > 0 ? QAUi.FailBg : QAUi.Surface2),
                  (notSeen.Count.ToString(), "not checked this time", QAUi.Surface2));

            // WP-PICK (D-063): values copied from the game code pass until a QA checks them
            var toCheck = (int?)m["toCheck"]?["count"] ?? 0;
            if (toCheck > 0) Note(toCheck == 1 ? "1 value from the game code still to check: it was copied from the code, so a bug in it would pass. Open Expected results to check it." : $"{toCheck} values from the game code still to check: they were copied from the code, so a bug in them would pass. Open Expected results to check them.", QAUi.WarnBg);
            var start = m["start"] as JObject;
            if (start != null && (bool?)start["setUp"] != true)
                Note($"This test case needs {QAWords.StartState((string)start["needed"])}. This check didn't start from it, so its failures may not be bugs.", QAUi.WarnBg);
            if (run["abortReason"]?.Type == JTokenType.String) Note("Stopped early: " + (string)run["abortReason"], QAUi.WarnBg);
            foreach (var ch in m["specChanges"] as JArray ?? new JArray())
                Note($"The expected results ({QAWords.SpecTitle((string)ch["name"])}) were changed during this check, at {QAWords.Clock((double?)ch["t"] ?? 0)}; later events were checked with the change.", QAUi.InfoBg);

            if (problems > 0)
            {
                Header("Problems");
                foreach (var (r, k) in failedChecks)
                    QAUi.Row(s_content, $"<b>{QAUi.Plain(r.@event)}</b>   <size=28><color={QAUi.T3}>{QAWords.Clock(r.t)}{(r.step != null ? " · step " + r.step : "")}</color></size>\n<color=#FFD3CC>{QAUi.Plain(QAValidatePanel.Says(k))}</color>", 34, QAUi.FailBg).lineSpacing = 1.1f;
                foreach (var (st, k) in stepFails)
                    QAUi.Row(s_content, $"<b>Step {st.step}: {QAUi.Plain(QAWords.StepShort(st.action))}</b>\n<color=#FFD3CC>{QAUi.Plain(k.expected)}, but {QAUi.Plain(k.actual)}</color>", 34, QAUi.FailBg);
                foreach (var u in unlockFails)
                    QAUi.Row(s_content, QAValidatePanel.UnlockHead(u), 34, QAUi.FailBg);
                foreach (var g in ruleRows.Where(x => x.verdict == "FAIL"))
                    QAUi.Row(s_content, $"<b>{QAUi.Plain(g.name)}</b>   <size=28><color={QAUi.T3}>{QAWords.Clock(g.t)} · rule {QAUi.Plain(g.rule)}</color></size>\n<color=#FFD3CC>{QAUi.Plain(QAValidatePanel.RuleSays(g))}</color>", 34, QAUi.FailBg).lineSpacing = 1.1f;
            }

            if (watchesEvents || rows.Count > 0)
            {
                Header($"Tracking events ({QAWords.Plural(rows.Count, "send")})");
                if (rows.Count == 0) QAUi.Row(s_content, watchList == null ? "No tracking event was sent during this check." : "No watched tracking event was sent during this check.", 32, QAUi.Surface);
                AddEventGroups(rows);
            }

            if (steps.Count > 0)
            {
                Header($"Steps of “{name}”");
                QAUi.Row(s_content, string.Join("\n", steps.Select(s =>
                    $"{s.step}. <b>{QAUi.Plain(QAWords.StepShort(s.action))}</b>  <color={StepWord(s).color}>{StepWord(s).word}</color>" +
                    (s.anchorT != null ? $"  <size=28><color={QAUi.T3}>at {QAWords.Clock(s.anchorT.Value)}</color></size>" : ""))), 32, QAUi.Surface).lineSpacing = 1.2f;
            }

            if (watchList == null || watchList.Contains(QAWatch.Unlocks) || unlocks.Count > 0) Header($"Feature unlocks ({QAWords.Plural(unlocks.Count, "check")})");
            var watch = m["watch"] as JArray;                                 // step 4b-d: null = everything was watched
            var watchesUnlocks = watch == null || watch.Any(w => (string)w == QAWatch.Unlocks);
            if (unlocks.Count == 0 && watchesUnlocks) QAUi.Row(s_content, "No unlock was checked: the check never entered a level.", 32, QAUi.Surface);
            AddUnlockGroups(unlocks);

            // step 4b-e: Game rules while playing
            if (ruleRows.Count > 0)   // step 4b-f: the watched topics' rules
            {
                Header($"Game rules ({QAWords.Plural(ruleRows.Count, "check")})");
                if (ruleRows.Count == 0) QAUi.Row(s_content, "No game rule was judged: nothing your rules name happened during this check.", 32, QAUi.Surface);
                foreach (var g in ruleRows)
                    QAUi.Row(s_content, $"{QAValidatePanel.RuleHead(g)}   <size=28><color={QAUi.T3}>{QAWords.Clock(g.t)}</color></size>\n<size=29>{QAUi.Plain(QAValidatePanel.RuleSays(g))}</size>", 30, g.verdict == "FAIL" ? QAUi.FailBg : QAUi.Surface).lineSpacing = 1.12f;
            }
            // step 4b-d: Saved progress while playing, then what was not watched
            var resumes = (m["resume"] as JArray ?? new JArray()).OfType<JObject>().Where(r => !((bool?)r["planted"] ?? false)).ToList();
            if (resumes.Count > 0)
            {
                Header($"Saved progress ({resumes.Count})");
                foreach (var r in resumes)
                    QAUi.Row(s_content, $"<b>Left at {QAWords.Clock((double?)r["t"] ?? 0)}</b> · <color={QAWords.VerdictHex((string)r["verdict"])}>{QAUi.Plain(QAWords.Verdict((string)r["verdict"]))}</color>\n<size=29>{QAUi.Plain((string)r["says"])}</size>",
                        30, (string)r["verdict"] == "FAIL" ? QAUi.FailBg : QAUi.Surface).lineSpacing = 1.12f;
            }
            if (watch != null)
            {
                var nw = (m["notWatched"] as JArray ?? new JArray()).OfType<JObject>().ToList();
                Header("Not watched this time");
                QAUi.Row(s_content, $"<color={QAUi.T3}>You watched {QAUi.Plain(string.Join(", ", watch.Select(w => (string)w)))}. " +
                    (nw.Count == 0 ? "Nothing else was sent." : "These were sent but not judged (neither passed nor failed):</color>\n" + string.Join("\n", nw.Select(x => $"· {QAUi.Plain((string)x["event"])} ×{(int)x["sends"]}  <size=26>({QAUi.Plain((string)x["topics"])})</size>"))) +
                    (nw.Count == 0 ? "</color>" : ""), 30, QAUi.Surface);
            }

            if (notSeen.Count > 0)
            {
                var lines = QAWords.NotSeenLines(notSeen.Select(n => (string)n["what"]), new HashSet<string>(unlocks.Select(u => u.feature)));
                Header("Not checked this time");
                QAUi.Row(s_content, $"<color={QAUi.T3}>You didn't play these parts, so they couldn't be checked (not bugs):</color>\n" + string.Join("\n", lines.Select(l => "· " + QAUi.Plain(l))), 30, QAUi.Surface);
            }
            var unexpected = m["unexpected"] as JArray ?? new JArray();
            if (unexpected.Count > 0)
            {
                Header($"Extra ({unexpected.Count})");
                QAUi.Row(s_content, $"<color={QAUi.T3}>Sent by the game but not in the expected results:</color>\n" + string.Join("\n", unexpected.Select(u => $"· {QAUi.Plain((string)u["what"])} ×{(int)u["count"]}")), 30, QAUi.Surface);
            }
            // step 4 (owner 2026-10-13): the tool's own planted events are not shown (a failed self-test stops the check before it starts)
        }

        // ------------------------------------------------------------------ compact report (WP-UX step 9b, owner 2026-10-07)

        /// One row per event name: its sends that passed in one row (when, tap: each send's parameters); a failed or
        /// extra send keeps its own row (tap: the details and the screenshot), as before.
        static void AddEventGroups(List<ValRow> rows)
        {
            foreach (var g in rows.OrderBy(r => r.seq).GroupBy(r => r.@event))
            {
                var odd = g.Where(r => r.verdict == "FAIL" || r.verdict == "UNEXPECTED").ToList();
                foreach (var r in odd) AddFold(QAValidatePanel.EventHead(r), QAValidatePanel.Detail(r), r.verdict == "FAIL" && QAValidatePanel.KnownOf(r) == null, s_open, r.seq, r.screenshot);
                var ok = g.Except(odd).ToList();
                if (ok.Count == 0) continue;
                var times = ok.Select(r => QAWords.Clock(r.t)).ToList();
                var when = times.Count > 6 ? string.Join(", ", times.Take(5)) + " … " + times[times.Count - 1] : string.Join(", ", times);
                var word = ok.All(r => r.verdict == ok[0].verdict) ? QAWords.Verdict(ok[0].verdict) : "Passed";
                var head = $"<b>{QAUi.Plain(g.Key)}</b>   <color={QAUi.T2}>{(ok.Count == 1 ? "once" : ok.Count + " times")}</color>   <color={QAWords.VerdictHex(ok[0].verdict)}><b>{(odd.Count > 0 ? (ok.Count == 1 ? "1 more " : ok.Count + " more ") + word.ToLowerInvariant() : word)}</b></color>" +
                           $"\n<size=28><color={QAUi.T3}>{when} · every parameter as expected · tap to see what was sent and expected</color></size>";
                // WP-TRUST T1: each send's proof, every parameter with what was sent and what was expected
                AddToggle(head, "Event_" + g.Key, group => { foreach (var r in ok) QAUi.Row(group, $"<b>{QAWords.Clock(r.t)}</b>{(r.step != null ? " · step " + r.step : "")}\n" +
                    string.Join("\n", QAValidatePanel.SendLines(r)), 28, QAUi.Field).lineSpacing = 1.12f; });
            }
        }

        /// Feature unlocks by kind (owner 2026-10-07: "all boosters in the same place, ads in the same place"): a small
        /// heading per kind (Boosters, Ads, Guides, Tutorials, Screens and popups), then one row per feature, its label and
        /// tutorial right under it, with every result of that feature in its row
        /// ("Hint booster · levels 1–5 / locked at 1–2 · usable at 3–5 / Passed at 2–5 · Skipped at 1: …"). Tap: each check.
        static void AddUnlockGroups(List<ValUnlockRow> unlocks)
        {
            var order = new Dictionary<string, int> { ["FAIL"] = 0, ["PASS"] = 1, ["NOT SEEN"] = 2, ["SKIPPED"] = 3, ["PENDING"] = 4 };
            int Kind(string id) => id.EndsWith(".label", StringComparison.Ordinal) ? 1 : id.StartsWith("tut.", StringComparison.Ordinal) ? 2 : 0;
            var features = unlocks.OrderBy(u => u.t).GroupBy(u => u.feature).Select(g => g.ToList()).ToList();
            foreach (var cat in features.GroupBy(f => QAWords.FeatureGroup(f[0].feature).key).OrderBy(c => QAWords.FeatureGroup(c.First()[0].feature).order))
            {
                var list = cat.OrderBy(f => QAWords.FeatureBase(f[0].feature), StringComparer.Ordinal).ThenBy(f => Kind(f[0].feature)).ToList();
                var allOk = list.All(f => f.All(u => u.verdict == "PASS"));
                var h = QAUi.Row(s_content, $"<b>{QAUi.Plain(QAWords.FeatureGroup(list[0][0].feature).name.ToUpperInvariant())}</b>{(allOk ? $"  <color={QAUi.Green}>all passed</color>" : "")}", 28, new Color(0, 0, 0, 0));
                h.color = QAUi.Text2;
                foreach (var checks in list)
                {
                    var f = checks[0].feature;
                    var fail = checks.Any(u => u.verdict == "FAIL");
                    var results = checks.GroupBy(u => (u.verdict, reason: QAWords.UnlockReason(u.verdict, u.detail, u.expected, u.code, u.screen)))
                                        .OrderBy(g => order.TryGetValue(g.Key.verdict, out var o) ? o : 5).ToList();
                    var resultText = checks.All(u => u.verdict == "PASS") ? $"<color={QAUi.Green}><b>Passed</b></color>"
                        : string.Join("\n", results.Select(g => $"<color={QAWords.VerdictHex(g.Key.verdict)}>{(g.Key.verdict == "PASS" ? "<b>Passed</b>" : QAWords.Verdict(g.Key.verdict))} at {QAWords.Levels(g.Select(u => u.level))}" +
                                                                 $"{(g.Key.reason.Length > 0 ? ": " + QAUi.Plain(g.Key.reason) : "")}</color>"));
                    var levels = checks.Select(u => u.level).Distinct().Count();
                    var head = $"<b>{QAUi.Plain(QAWords.Feature(f))}</b>   <size=28><color={QAUi.T3}>level{(levels > 1 ? "s" : "")} {QAWords.Levels(checks.Select(u => u.level))}</color></size>" +
                               $"\n<size=29><color={QAUi.T2}>{QAUi.Plain(QAWords.ValueRuns(checks.Select(u => (u.level, u.expected))))}</color></size>\n<size=29>{resultText}</size>";
                    AddToggle(head, "Unlock_" + f, group =>
                    {
                        foreach (var u in checks)
                        {
                            QAUi.Row(group, $"<b>Level {u.level}</b> · {QAUi.Plain(QAWords.Verdict(u.verdict))}\n" + QAValidatePanel.UnlockDetail(u), 28, QAUi.Field).lineSpacing = 1.12f;
                            if (u.screenshot != null) { var shot = u.screenshot; QAUi.Row(group, $"<color={QAUi.Link.ToHexRgb()}>See the screenshot</color>", 30, QAUi.InfoBg, () => ShowImage(shot), "Shot"); }
                        }
                    }, fail ? QAUi.FailBg : QAUi.Surface);
                }
            }
        }

        /// A row that shows or hides the rows under it.
        static void AddToggle(string head, string name, Action<RectTransform> fill, Color? bg = null)
        {
            RectTransform group = null;
            QAUi.Row(s_content, head, 32, bg ?? QAUi.Surface, () => { group.gameObject.SetActive(!group.gameObject.activeSelf); QAUi.Rebuild(s_content); }, name).lineSpacing = 1.1f;
            group = Group(); fill(group); group.gameObject.SetActive(false);
        }

        /// A long value shortened for one line: UUIDs as "0bd232ba…b5f9", others at 40 characters.
        static string Short(string v)
        {
            if (string.IsNullOrEmpty(v)) return v ?? "";
            if (v.Length == 36 && v[8] == '-' && v[13] == '-') return v.Substring(0, 8) + "…" + v.Substring(32);
            return v.Length > 40 ? v.Substring(0, 37) + "…" : v;
        }

        // ------------------------------------------------------------------ an automatic test set
        static void AddSuite(JObject report, JObject run)
        {
            var result = (string)run["result"];
            var kind = QAWords.ReportKind((string)run["suite"]);
            SetBanner($"{kind}: {QAWords.Verdict(result).ToLowerInvariant()}", $"{Started(run)} · {QAWords.Duration((double?)run["durationSec"] ?? 0)}", result);
            if (run["abortReason"]?.Type == JTokenType.String) Note("Stopped early: " + (string)run["abortReason"], QAUi.WarnBg);
            // WP-AUTO step 3b (D-069): the tests' feature-unlock checks, grouped as in a Live Check report
            var unlocks = (report["module"]?["unlocks"] as JArray ?? new JArray()).ToObject<List<ValUnlockRow>>().Where(u => !u.planted).ToList();
            if (unlocks.Count > 0)
            {
                Header($"Feature unlocks ({QAWords.Plural(unlocks.Count, "check")})");
                AddUnlockGroups(unlocks);
            }
            // WP-AUTO step 3c (D-070): the tests' tracking events, one row per event as in a Live Check report, and each test
            // case's steps
            var tracking = (report["module"]?["tracking"] as JArray ?? new JArray()).ToObject<List<ValRow>>().Where(r => !r.planted).ToList();
            var cases = (report["module"]?["cases"] as JArray ?? new JArray()).OfType<JObject>().Where(c => (string)c["result"] != "SKIPPED").ToList();
            if (tracking.Count > 0 || cases.Count > 0)
            {
                var toCheck = (int?)report["module"]?["toCheck"]?["count"] ?? 0;
                if (toCheck > 0) Note(toCheck == 1 ? "1 value from the game code still to check: it was copied from the code, so a bug in it would pass. Open Expected results to check it." : $"{toCheck} values from the game code still to check: they were copied from the code, so a bug in them would pass. Open Expected results to check them.", QAUi.WarnBg);
                Header($"Tracking events ({tracking.Count} sent)");
                if (tracking.Count == 0) QAUi.Row(s_content, "No tracking event was checked in this run.", 32, QAUi.Surface);
                AddEventGroups(tracking);
                // WP-TRUST T2: the events you test that no test of this run made the game send
                var nc = (report["module"]?["notChecked"] as JArray ?? new JArray()).OfType<JObject>().ToList();
                if (nc.Count > 0)
                    QAUi.Row(s_content, $"<b>Not checked in this run ({nc.Count})</b>\n" + string.Join("\n", nc.Select(n => $"{QAUi.Plain((string)n["event"])}{(string.IsNullOrEmpty((string)n["description"]) ? "" : $"  <color={QAUi.T3}>sent when: {QAUi.Plain((string)n["description"])}</color>")}")) +
                        $"\n<size=28><color={QAUi.T3}>No test did what makes the game send these. Not failures: add a test case that does it, or check them in a Live Check.</color></size>", 30, QAUi.Surface).lineSpacing = 1.15f;
                foreach (var c in cases)
                {
                    var steps = (c["steps"] as JArray ?? new JArray()).ToObject<List<ValStep>>();
                    var never = TrackingCaseRecord.NotSent((c["notSeen"] as JArray ?? new JArray()).ToObject<List<ValNotSeen>>());
                    Header($"Steps of “{QAUi.Plain(QAWords.CaseName((string)c["id"], (string)c["title"]))}”");
                    QAUi.Row(s_content, string.Join("\n", steps.Select(s =>
                        $"{s.step}. <b>{QAUi.Plain(QAWords.StepShort(s.action))}</b>  <color={StepWord(s).color}>{StepWord(s).word}</color>" +
                        (s.anchorT != null ? $"  <size=28><color={QAUi.T3}>at {QAWords.Clock(s.anchorT.Value)}</color></size>" : ""))) +
                        string.Concat(never.Select(n => $"\n<color={QAUi.Red}>Step {n.step}: {QAUi.Plain(n.ev)} was never sent</color>")), 32, never.Count > 0 ? QAUi.FailBg : QAUi.Surface).lineSpacing = 1.2f;
                }
            }
            // WP-AUTO step 3d (D-071): the levels played, the count first, then each level that did not pass in words
            var levels = (report["module"]?["levels"] as JArray ?? new JArray()).OfType<JObject>().Where(l => !((bool?)l["planted"] ?? false)).ToList();
            if (levels.Count > 0)
            {
                var notWon = levels.Where(l => (string)l["result"] != "PASS").ToList();
                Header($"Levels ({levels.Count})");
                QAUi.Row(s_content, $"{QAWords.Plural(levels.Count - notWon.Count, "level")} won, as expected" + (notWon.Count > 0 ? $" · <color={QAUi.Red}>{notWon.Count} not</color>" : "") +
                    $"\n<size=28><color={QAUi.T3}>levels {QAWords.Levels(levels.Select(l => (int)l["level"]))}: a level passes when it opens, is won, the win popup comes and the next level is saved</color></size>", 32, notWon.Count > 0 ? QAUi.FailBg : QAUi.Surface).lineSpacing = 1.15f;
                foreach (var l in notWon)
                    QAUi.Row(s_content, $"<b>Level {(int)l["level"]}</b> · {QAUi.Plain(QAWords.Verdict((string)l["result"]))}\n<size=29>{QAUi.Plain((string)l["says"])}</size>", 30, (string)l["result"] == "SKIPPED" ? QAUi.Surface : QAUi.FailBg).lineSpacing = 1.12f;
            }
            // WP-AUTO step 3e (D-074): each level left and come back to, before and after, and who did the outside step
            var resumes = (report["module"]?["resume"] as JArray ?? new JArray()).OfType<JObject>().Where(l => !((bool?)l["planted"] ?? false)).ToList();
            if (resumes.Count > 0)
            {
                Header($"Saved progress ({resumes.Count})");
                foreach (var l in resumes)
                {
                    var res = (string)l["result"];
                    string Pic(JToken p) => p?.Type == JTokenType.Object ? $"level {(int)p["level"]}, {QAWords.Plural((int)p["hearts"], "heart")}, {(string)p["progress"]}" : "not read";
                    var how = (string)l["how"] == "relaunch" ? "Closed and opened again" : (string)l["how"] == "app" ? "Left the app and came back" : "Back to Home";
                    var caseId = l["caseId"]?.Type == JTokenType.String ? $"Case {(string)l["caseId"]}: " : "";   // step 4b-c: a tester's case
                    QAUi.Row(s_content, $"<b>{QAUi.Plain(caseId + how)}</b> · <color={QAWords.VerdictHex(res)}>{QAUi.Plain(QAWords.Verdict(res))}</color>" +
                        $"\n<size=29>{QAUi.Plain((string)l["says"])}</size>" +
                        $"\n<size=28><color={QAUi.T3}>before: {QAUi.Plain(Pic(l["before"]))} · after: {QAUi.Plain(Pic(l["after"]))}{(l["helper"]?.Type == JTokenType.String ? $" · {QAUi.Plain((string)l["tier"])}: {QAUi.Plain((string)l["helper"])}" : "")}</color></size>",
                        30, res == "PASS" || res == "SKIPPED" ? QAUi.Surface : QAUi.FailBg).lineSpacing = 1.12f;
                }
            }
            // WP-AUTO step 4b-c: the testers' Level cases, each with its facts
            var lcases = (report["module"]?["levelCases"] as JArray ?? new JArray()).OfType<JObject>().Where(l => !((bool?)l["planted"] ?? false)).ToList();
            if (lcases.Count > 0)
            {
                Header($"Level cases ({lcases.Count})");
                foreach (var l in lcases)
                {
                    var res = (string)l["result"];
                    var facts = (l["checks"] as JArray ?? new JArray()).OfType<JObject>().Select(k =>
                        $"<color={QAWords.VerdictHex((string)k["verdict"] == "NOT JUDGED" ? "SKIPPED" : (string)k["verdict"])}>{QAUi.Plain((string)k["when"])}, {QAUi.Plain((string)k["check"])}: {QAUi.Plain((string)k["actual"])}</color>");
                    QAUi.Row(s_content, $"<b>Case {QAUi.Plain((string)l["id"])}</b> · level {(int)l["level"]} · <color={QAWords.VerdictHex(res)}>{QAUi.Plain(QAWords.Verdict(res))}</color>" +
                        $"\n<size=29>{QAUi.Plain((string)l["says"])}</size>" +
                        $"\n<size=28>{string.Join("\n", facts)}</size>",
                        30, res == "PASS" || res == "SKIPPED" ? QAUi.Surface : QAUi.FailBg).lineSpacing = 1.12f;
                }
            }
            if (run["stateRestore"]?.Type == JTokenType.String && (string)run["stateRestore"] != "restored") Note("Your game progress could not be put back: " + (string)run["stateRestore"], QAUi.WarnBg);
            // step 4 (owner 2026-10-13): a self-check shows only when it did not catch its planted mistake
            var tests = new JArray((report["tests"] as JArray ?? new JArray()).OfType<JObject>().Where(t => (string)t["expectedResult"] == null || !((bool?)t["controlMatched"] ?? false)));
            Header($"Tests ({tests.Count}) · tap a row for its steps");
            var i = 0;
            foreach (JObject t in tests)
            {
                var r = (string)t["result"];
                var control = (string)t["expectedResult"] != null;
                var knownId = t["knownIssue"]?.Type == JTokenType.String ? (string)t["knownIssue"] : null;
                var word = r == "KNOWN" && knownId != null ? $"Known bug {knownId}" : QAWords.Verdict(r);   // the finding once (D-074)
                var known = knownId != null && r != "KNOWN" ? $"  <color={QAUi.Yellow}>known bug {knownId}</color>" : "";
                var head = $"<b>{QAUi.Plain((string)t["title"])}</b>   <color={QAWords.VerdictHex(r)}><b>{QAUi.Plain(word)}</b></color>{(control ? $"  <color={QAUi.T3}>self-check: a mistake planted on purpose</color>" : "")}{known}";
                if (t["failure"]?.Type == JTokenType.String)
                {
                    var why = r == "KNOWN" ? System.Text.RegularExpressions.Regex.Replace((string)t["failure"], @"^known bug [^:]+: ", "") + " · a bug already proven, not new" : (string)t["failure"];
                    head += $"\n<size=29><color={(r == "SKIPPED" ? QAUi.T3 : r == "KNOWN" ? QAUi.Yellow : QAUi.Red)}>{QAUi.Plain(Trim(why, 220))}</color></size>";
                }
                // who did the step outside the app (D-074): the PC (T3) or a person (T2)
                if (t["helper"]?.Type == JTokenType.String) head += $"\n<size=28><color={QAUi.T3}>{QAUi.Plain((string)t["helper"])} ({QAUi.Plain((string)t["tier"])})</color></size>";
                var shots = (t["screenshots"] as JArray ?? new JArray()).Select(s => (string)s).ToList();
                AddFold(head, DetailText(t), r == "FAIL" && !control, s_open, -(++i), shots.FirstOrDefault());   // event rows use their seq
            }
        }

        static void AddTechnical(JObject report, string folder)
        {
            var sb = new StringBuilder();
            var run = (JObject)report["run"];
            sb.Append($"session {s_runId} · {(string)run["mode"]} · result {(string)run["result"]}");
            var m = report["module"] as JObject;
            foreach (var x in m?["specs"] as JArray ?? new JArray()) sb.Append($"\nexpected results {(string)x["name"]} {(string)x["origin"]} sha {(string)x["sha"]}{(string.IsNullOrEmpty((string)x["editedBy"]) ? "" : " · edited by " + QAUi.Plain((string)x["editedBy"]))}");
            if (m?["fixture"]?.Type == JTokenType.String) sb.Append($"\nfixture {(string)m["fixture"]}");
            foreach (var x in m?["notTested"] as JArray ?? new JArray()) sb.Append($"\nnot tested (in the game code, not picked, or unticked): {QAUi.Plain((string)x["what"])} ×{(int)x["count"]}");
            foreach (var x in m?["toCheck"]?["items"] as JArray ?? new JArray()) sb.Append($"\nfrom the game code, still to check: {QAUi.Plain((string)x)}");
            foreach (var p in report["probes"] as JArray ?? new JArray()) sb.Append($"\ntool check {(string)p["selfTest"]} {QAUi.Plain((string)p["name"])}: {QAUi.Plain((string)p["detail"])}");
            var errors = report["unexpectedErrors"] as JArray ?? new JArray();
            sb.Append(errors.Count == 0 ? "\nno unexpected errors" : "\n" + string.Join("\n", errors.Select(e => $"error ×{(int)e["count"]} {QAUi.Plain((string)e["message"])} (first: {(string)e["firstTest"]})")));
            var artifacts = (report["artifacts"] as JArray ?? new JArray()).Select(a => (string)a).ToList();
            sb.Append($"\nfiles: {string.Join(", ", artifacts.Where(a => !a.StartsWith("screenshots/")))} · {artifacts.Count(a => a.StartsWith("screenshots/"))} screenshot(s)");
            sb.Append($"\nfolder: {QAUi.Plain(folder)}\non the PC: QA Tool → Copy reports from phone (Pull-Runs.ps1)");
            Fold("Technical details", sb.ToString());
        }

        // ------------------------------------------------------------------ building blocks
        static void Header(string text)
        {
            var h = QAUi.Row(s_content, $"<b>{text}</b>", 38, new Color(0, 0, 0, 0));
            h.color = QAUi.Text2;
        }

        static void Note(string text, Color bg) => QAUi.Row(s_content, QAUi.Plain(text), 31, bg).lineSpacing = 1.1f;

        static void Tiles(params (string num, string label, Color bg)[] tiles)
        {
            var row = QAUi.Child(s_content, "Tiles");
            row.gameObject.AddComponent<LayoutElement>().minHeight = 170;
            for (int i = 0; i < tiles.Length; i++)
            {
                var c = QAUi.Child(row, "Tile_" + i); QAUi.Columns(c, i / (float)tiles.Length, (i + 1) / (float)tiles.Length, 14);
                QAUi.Panel(c, tiles[i].bg, false);
                var t = QAUi.Child(c, "Text"); QAUi.Stretch(t, 22, 14, 14, 10);
                QAUi.Label(t, $"<b><size=54>{tiles[i].num}</size></b>\n<color={QAUi.T2}>{tiles[i].label}</color>", 28);
            }
        }

        /// A vertical group in the scroll content, for rows shown on a tap.
        static RectTransform Group()
        {
            var g = QAUi.Child(s_content, "Group");
            var v = g.gameObject.AddComponent<VerticalLayoutGroup>();
            v.childControlWidth = true; v.childControlHeight = true; v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            v.spacing = 8; v.padding = new RectOffset(30, 0, 0, 0);
            return g;
        }

        static void AddFold(string head, string detail, bool failed, HashSet<int> open, int key, string screenshot)
        {
            RectTransform group = null;
            QAUi.Row(s_content, head, 34, failed ? QAUi.FailBg : QAUi.Surface, () =>
            {
                if (!open.Remove(key)) open.Add(key);
                group.gameObject.SetActive(open.Contains(key));
                QAUi.Rebuild(s_content);
            }, "Row_" + key).lineSpacing = 1.1f;
            group = Group();
            QAUi.Row(group, detail, 29, QAUi.Field).lineSpacing = 1.12f;
            if (screenshot != null)
            {
                var shot = screenshot;
                QAUi.Row(group, $"<color={QAUi.Link.ToHexRgb()}>See the screenshot</color>", 30, QAUi.InfoBg, () => ShowImage(shot), "Shot");
            }
            group.gameObject.SetActive(open.Contains(key));
        }

        static void Fold(string title, string text)
        {
            RectTransform group = null;
            QAUi.Row(s_content, $"<b>{title}</b>  <color={QAUi.T3}>(for developers · tap to open)</color>", 32, QAUi.Surface, () => { group.gameObject.SetActive(!group.gameObject.activeSelf); QAUi.Rebuild(s_content); }, "Fold");
            group = Group();
            QAUi.Row(group, $"<size=24><color={QAUi.T3}>{text}</color></size>", 24, QAUi.Field);
            group.gameObject.SetActive(false);
        }

        static string DetailText(JObject t)
        {
            var sb = new StringBuilder();
            var steps = t["steps"] as JArray ?? new JArray();
            sb.Append("<b>Steps</b>");
            if (steps.Count == 0) sb.Append("\n(none recorded)");
            foreach (var s in steps)
                sb.Append($"\n{(int)s["n"]}. {QAUi.Plain((string)s["action"])}{(s["target"]?.Type == JTokenType.String ? " → " + QAUi.Plain((string)s["target"]) : "")}  <color={QAWords.VerdictHex((string)s["result"])}>{QAWords.Verdict((string)s["result"])}</color>{(s["note"]?.Type == JTokenType.String ? "  " + QAUi.Plain(Trim((string)s["note"], 200)) : "")}");
            if (t["finding"] is JObject f)
            {
                sb.Append($"\n\n<b>Finding {(string)f["id"]}</b> ({QAWords.Verdict((string)f["result"])})");
                var pre = f["preconditions"] as JArray;
                if (pre != null && pre.Count > 0) sb.Append("\nBefore: " + QAUi.Plain(string.Join("; ", pre.Select(x => (string)x))));
                if (f["expected"]?.Type == JTokenType.String) sb.Append($"\nExpected: {QAUi.Plain((string)f["expected"])} (from {QAUi.Plain((string)f["source"])})");
                sb.Append($"\nWhat happened: {QAUi.Plain(Trim((string)f["actual"], 400))}");
            }
            sb.Append($"\n\n<size=24><color={QAUi.T3}>{(string)t["id"]} · {(string)t["tier"]} {(string)t["input"]} · {(long?)t["durationMs"] ?? 0} ms</color></size>");
            return sb.ToString();
        }

        static string Trim(string s, int n) => s == null ? "" : s.Length <= n ? s : s.Substring(0, n) + "...";

        static void ShowImage(string rel)
        {
            var path = Path.Combine(s_folder, rel);
            if (!File.Exists(path)) { s_status.text = "The screenshot file is missing: " + rel; return; }
            CloseImage();
            s_texture = new Texture2D(2, 2);
            if (!s_texture.LoadImage(File.ReadAllBytes(path))) { s_status.text = "The screenshot can't be opened: " + rel; CloseImage(); return; }
            s_image.texture = s_texture;
            s_imageFit.aspectRatio = s_texture.width / (float)s_texture.height;
            s_imageCaption.text = "Screenshot  ·  tap to close";
            s_imageLayer.SetActive(true);
            s_imageLayer.transform.SetAsLastSibling();
            QALog.Info(Module, $"screenshot {rel} {s_texture.width}x{s_texture.height}");
        }

        static void CloseImage()
        {
            if (s_imageLayer != null) s_imageLayer.SetActive(false);
            if (s_texture != null) { UnityEngine.Object.Destroy(s_texture); s_texture = null; }
        }

        static void Share()
        {
            if (s_summary == null) { s_status.text = "Nothing to share: this report has no summary."; return; }
            var text = s_summary.TrimEnd() + $"\n\nFull report: {s_runId} (on the PC: QA Tool → Copy reports from phone)";
            QAShare.ShareText("QA report " + s_runId, text);
            s_status.text = QAShare.LastResult;
        }
    }

    internal static class QAColorText
    {
        public static string ToHexRgb(this Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);
    }
}
