using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace QA.Automation
{
    /// Writes one run's report (REPORT_FORMATS sections 1 to 3): report.json, report.html, summary.md, log.txt,
    /// events.jsonl, plus the screenshots already in the folder. Module sections (sections 4 to 9) come with each suite.
    /// A test type's own report section (REPORT_FORMATS sections 4 to 10). Null answers fall back to the standard ones.
    public interface IReportModule
    {
        string ReportType { get; }                              // report.json "reportType"
        JObject Counts(RunRecord run);                          // replaces the test counts, or null
        JObject Module(RunRecord run);                          // report.json "module"
        string SummaryCard(RunRecord run, JObject env);         // null = the standard card (REPORT_FORMATS 2.1)
        string Html(RunRecord run);                             // the module section of report.html
    }

    public static class ReportWriter
    {
        public static readonly string[] KnownSpecs = { "tracking_plan", "unlock_flow", "iap_spec", "level_spec", "test_settings", "allowlist", "test_manifest" };

        public static string Write(RunRecord run, string folder, int logFromSeq, int eventFromSeq = 0, IReportModule module = null)
        {
            Directory.CreateDirectory(folder);
            var env = Environment();
            var logLines = LogProbe.Since(logFromSeq);
            File.WriteAllLines(Path.Combine(folder, "log.txt"), logLines.Select(l => $"{l.Seq,6} {QALog.Num(l.T, "0.000"),10} {Short(l.Type)} {l.Message}{(l.Stack != null && l.IsError ? "\n        " + l.Stack.Replace("\n", "\n        ") : "")}"));
            var events = QAProbes.Events.Since(eventFromSeq);
            File.WriteAllLines(Path.Combine(folder, "events.jsonl"), events.Select(e => JsonConvert.SerializeObject(new JObject
            {
                ["seq"] = e.Seq, ["t"] = Math.Round(e.T, 3), ["layer"] = e.Layer, ["agent"] = e.Agent, ["name"] = e.Name,
                ["params"] = JObject.FromObject(e.Params ?? new Dictionary<string, object>()), ["testId"] = e.TestId,
            })));

            run.artifacts = new List<string> { "report.json", "report.html", "summary.md", "log.txt", "events.jsonl" };
            var shots = Path.Combine(folder, "screenshots");
            if (Directory.Exists(shots)) run.artifacts.AddRange(Directory.GetFiles(shots).Select(f => "screenshots/" + Path.GetFileName(f)).OrderBy(x => x, StringComparer.Ordinal));

            var json = BuildJson(run, env);
            // WP-AUTO step 3b (D-069): feature-unlock checks of the tests, stored as the Live Check stores them
            var unlocks = run.tests.SelectMany(t => t.unlocks ?? new List<ValUnlockRow>()).ToList();
            if (unlocks.Count > 0)
            {
                var real = unlocks.Where(r => !r.planted).ToList();
                json["module"]["unlocks"] = JArray.FromObject(unlocks);
                json["counts"]["unlocks"] = new JObject { ["checks"] = real.Count, ["pass"] = real.Count(r => r.verdict == "PASS"), ["fail"] = real.Count(r => r.verdict == "FAIL"), ["skipped"] = real.Count(r => r.verdict == "SKIPPED" || r.verdict == "NOT SEEN") };
            }
            // WP-AUTO step 3c (D-070): the tests' tracking events, stored as the Live Check stores them, plus each test case's steps
            var tracking = run.tests.SelectMany(t => t.tracking ?? new List<ValRow>()).ToList();
            var cases = run.tests.Where(t => t.trackingCase != null).ToList();
            if (tracking.Count > 0 || cases.Count > 0)
            {
                var s = JsonSerializer.Create(new JsonSerializerSettings { NullValueHandling = NullValueHandling.Include });
                json["module"]["tracking"] = JArray.FromObject(tracking, s);
                json["module"]["cases"] = new JArray(cases.Select(t => { var o = JObject.FromObject(t.trackingCase, s); o["test"] = t.id; o["result"] = t.result; return o; }));
                var c = TrackingCounts(run);
                json["counts"]["tracking"] = new JObject { ["sends"] = c.sends, ["pass"] = c.pass, ["fail"] = c.fail, ["extra"] = c.extra, ["notSent"] = c.notSent };
                var toCheck = QASpecs.Tracking?.ToCheck() ?? new List<string>();
                json["module"]["toCheck"] = new JObject { ["count"] = toCheck.Count, ["items"] = new JArray(toCheck) };
                // WP-TRUST T2: the tested events no test made the game send (the planted control's sends don't count)
                var notChecked = Suites.Tracking.TrackingPlay.NotChecked(QASpecs.Tracking, tracking.Where(r => !r.planted));
                json["module"]["notChecked"] = new JArray(notChecked.Select(n => new JObject { ["event"] = n.ev, ["description"] = n.description }));
            }
            // WP-AUTO step 3d (D-071): one row per level played, with its test's result
            var levels = run.tests.Where(t => t.level != null).ToList();
            if (levels.Count > 0)
            {
                var s = JsonSerializer.Create(new JsonSerializerSettings { NullValueHandling = NullValueHandling.Include });
                json["module"]["levels"] = new JArray(levels.Select(t => { var o = JObject.FromObject(t.level, s); o["test"] = t.id; o["result"] = t.result; o["says"] = Suites.Levels.LevelRun.Says(t.level, t.result, t.failure); return o; }));
                var c = LevelCounts(run);
                json["counts"]["levels"] = new JObject { ["levels"] = c.levels, ["won"] = c.won, ["failed"] = c.failed, ["skipped"] = c.skipped };
            }
            // WP-AUTO step 3e (D-074): each level left and come back to, before and after, with who did the outside step
            var resumes = run.tests.Where(t => t.resume != null).ToList();
            if (resumes.Count > 0)
            {
                var s = JsonSerializer.Create(new JsonSerializerSettings { NullValueHandling = NullValueHandling.Include });
                json["module"]["resume"] = new JArray(resumes.Select(t => { var o = JObject.FromObject(t.resume, s); o["test"] = t.id; o["result"] = t.result; o["tier"] = t.tier; o["helper"] = t.helper; o["says"] = ResumeSays(t); return o; }));
            }
            // WP-AUTO step 4b-c: each Level case, its facts judged at their moments
            var lcs = run.tests.Where(t => t.levelCase != null).ToList();
            if (lcs.Count > 0)
            {
                var s = JsonSerializer.Create(new JsonSerializerSettings { NullValueHandling = NullValueHandling.Include });
                json["module"]["levelCases"] = new JArray(lcs.Select(t => { var o = JObject.FromObject(t.levelCase, s); o["test"] = t.id; o["result"] = t.result; o["says"] = Suites.Levels.LevelCaseRun.Says(t.levelCase, t.result, t.failure); return o; }));
            }
            if (module != null)
            {
                json["reportType"] = module.ReportType;
                var counts = module.Counts(run);
                if (counts != null) json["counts"] = counts;
                json["module"] = module.Module(run) ?? new JObject();
            }
            File.WriteAllText(Path.Combine(folder, "report.json"), json.ToString(Formatting.Indented));
            var summary = module?.SummaryCard(run, env) ?? SummaryCard(run, env);
            File.WriteAllText(Path.Combine(folder, "summary.md"), summary);
            File.WriteAllText(Path.Combine(folder, "report.html"), Html(run, env, summary, module));
            return folder;
        }

        static string Short(LogType t) => t == LogType.Log ? "I" : t == LogType.Warning ? "W" : t == LogType.Error ? "E" : t == LogType.Exception ? "X" : "A";

        // ---------------------------------------------------------------- environment
        static JObject Environment()
        {
            var m = TestRegistry.Manifest;
            var facts = QAEnvironment.Current();
            var device = DeviceFacts.Describe();
            return new JObject
            {
                ["app"] = new JObject
                {
                    ["package"] = Application.identifier, ["versionName"] = Application.version, ["versionCode"] = m?.build?.versionCode ?? 0,
                    ["defines"] = new JArray((m?.build?.defines ?? new List<string>()).ToArray()), ["obfuscated"] = facts?.Obfuscated,
                    ["scriptingBackend"] = Application.isEditor ? "Editor (Mono)" : "IL2CPP", ["unityVersion"] = Application.unityVersion,
                    ["gitCommit"] = m?.build?.commit, ["buildProfile"] = m?.build?.profile, ["builtAtUtc"] = m?.build?.builtAtUtc,
                    ["sdkVersion"] = typeof(ReportWriter).Assembly.GetName().Version.ToString(),
                    ["specs"] = JArray.FromObject(SpecStore.Describe(KnownSpecs)),
                },
                ["device"] = JObject.FromObject(device),
                ["services"] = facts == null ? new JObject { ["provider"] = "none (game adapter not active)" } : new JObject
                {
                    ["firebaseProjectId"] = facts.FirebaseProjectId, ["firebaseIsDev"] = string.IsNullOrEmpty(facts.FirebaseProjectId) ? null : (JToken)(facts.FirebaseProjectId == QAEnvironment.Expected.FirebaseProjectId),
                    ["adjustEnv"] = facts.AdjustSandbox == null ? "unknown" : facts.AdjustSandbox.Value ? "sandbox" : "production",
                    ["iapReceiptEnv"] = facts.IapReceiptDev == null ? "unknown" : facts.IapReceiptDev.Value ? "dev" : "production",
                    // adMode = the kind of ads the build has (real until fake ads, WP-10); adsOn = the game's ads switch when the
                    // report is written (step 4: "Real ads were shown" said so with ads off; null = can't be read)
                    ["adMode"] = facts.AdMode, ["adsOn"] = QAGame.Play?.AdsOn, ["iapMode"] = facts.IapMode, ["captureLayers"] = new JArray(facts.CaptureLayers.ToArray()),
                    ["evidence"] = new JArray(facts.Evidence.ToArray()),
                },
            };
        }

        // ---------------------------------------------------------------- json
        static JObject BuildJson(RunRecord run, JObject env)
        {
            var settings = new JsonSerializer { NullValueHandling = NullValueHandling.Include };
            int C(string r) => run.tests.Count(t => t.result == r && t.expectedResult == null);
            return new JObject
            {
                ["schema"] = "qa-report/1.0",
                ["reportType"] = ReportType(run.suite),
                ["run"] = new JObject
                {
                    ["runId"] = run.runId, ["suite"] = run.suite, ["suiteVersion"] = run.suiteVersion, ["mode"] = run.mode, ["source"] = run.source,
                    ["startedUtc"] = run.startedUtc, ["endedUtc"] = run.endedUtc, ["durationSec"] = run.durationSec,
                    ["resumedCount"] = run.resumedCount, ["result"] = run.result, ["abortReason"] = run.abortReason, ["stateRestore"] = run.stateRestore,
                    ["tiers"] = new JArray(run.tiers ?? new string[0]),
                },
                ["counts"] = new JObject
                {
                    ["pass"] = C("PASS"), ["fail"] = C("FAIL"), ["known"] = C("KNOWN"), ["flaky"] = C("FLAKY"), ["skipped"] = C("SKIPPED"),
                    ["blocked"] = C("BLOCKED"), ["assistTimeout"] = C("ASSIST_TIMEOUT"), ["incomplete"] = C("INCOMPLETE"),
                    ["controls"] = new JObject { ["total"] = run.tests.Count(t => t.expectedResult != null), ["matched"] = run.tests.Count(t => t.expectedResult != null && t.controlMatched) },
                },
                ["environment"] = env,
                ["tests"] = JArray.FromObject(run.tests, settings),
                ["module"] = new JObject(),
                ["probes"] = JArray.FromObject(run.probes, settings),
                ["unexpectedErrors"] = JArray.FromObject(run.unexpectedErrors, settings),
                ["allowlistedErrors"] = JArray.FromObject(run.allowlistedErrors, settings),
                ["artifacts"] = new JArray(run.artifacts.ToArray()),
            };
        }

        static string ReportType(string suite)
        {
            switch ((suite ?? "").ToUpperInvariant())
            {
                case "FLOW": return "flow"; case "IAP": return "iap"; case "LVL": return "levels"; case "REG": return "regression";
                case "TRK": return "tracking"; case "CONTRACT": return "contract"; case "SELF": return "self"; case "VAL": return "validation";
                default: return (suite ?? "").ToLowerInvariant();
            }
        }

        // ---------------------------------------------------------------- summary card (REPORT_FORMATS 2.1)
        static string SummaryCard(RunRecord run, JObject env)
        {
            var d = env["device"];
            var services = env["services"];
            int C(string r) => run.tests.Count(t => t.result == r && t.expectedResult == null);
            var controls = run.tests.Where(t => t.expectedResult != null).ToList();
            var sb = new StringBuilder();
            sb.AppendLine($"# {SuiteName(run.suite)} - {run.result} · {Application.productName} {Application.version} ({env["app"]["versionCode"]}) · {d["model"]} ({d["class"]}) · {DateTime.Parse(run.startedUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime():yyyy-MM-dd}");
            var dur = TimeSpan.FromSeconds(run.durationSec);
            sb.AppendLine($"Run {run.runId} · {(int)dur.TotalMinutes} min {dur.Seconds} s · T1 {run.tests.Count(t => t.tier == "T1")} / T2 {run.tests.Count(t => t.tier == "T2")} / T3 {run.tests.Count(t => t.tier == "T3")}{(run.resumedCount > 0 ? $" · resumed {run.resumedCount}x" : "")}");
            if (run.abortReason != null) sb.AppendLine($"ABORTED: {run.abortReason}");
            if (run.stateRestore != null) sb.AppendLine($"Game save after the run: {run.stateRestore} (RULES R7.2)");
            sb.AppendLine($"Passed {C("PASS")} · Failed {C("FAIL")} · Known {C("KNOWN")} · Flaky {C("FLAKY")} · Skipped {C("SKIPPED")} · Blocked {C("BLOCKED")}" +
                          (controls.Count > 0 ? $" · Negative controls {controls.Count(t => t.controlMatched)}/{controls.Count} {(controls.All(t => t.controlMatched) ? "✓" : "✗")}" : ""));
            var failures = run.tests.Where(t => t.expectedResult == null && (t.result == "FAIL" || t.result == "FLAKY" || t.result == "ASSIST_TIMEOUT" || t.result == "INCOMPLETE")).ToList();
            var badControls = controls.Where(t => !t.controlMatched).ToList();
            if (failures.Count > 0 || badControls.Count > 0)
            {
                sb.AppendLine("Failures:");
                foreach (var t in failures) sb.AppendLine($"- {t.id} · {t.failure}");
                foreach (var t in badControls) sb.AppendLine($"- {t.id} · negative control expected {t.expectedResult} but was {t.result}{(t.failure != null ? ": " + t.failure : "")}");
            }
            var known = run.tests.Where(t => t.result == "KNOWN" && t.expectedResult == null).ToList();
            if (known.Count > 0) sb.AppendLine("Known: " + string.Join(", ", known.Select(t => $"{t.knownIssue} ({t.id})")));
            var unl = run.tests.Where(t => t.expectedResult == null).SelectMany(t => t.unlocks ?? new List<ValUnlockRow>()).Where(r => !r.planted).ToList();
            if (unl.Count > 0) sb.AppendLine($"Feature unlocks: {unl.Count} checks · passed {unl.Count(r => r.verdict == "PASS")} · failed {unl.Count(r => r.verdict == "FAIL")} · skipped {unl.Count(r => r.verdict == "SKIPPED" || r.verdict == "NOT SEEN")}");
            var trk = TrackingCounts(run);
            if (trk.sends > 0 || trk.notSent > 0)
                sb.AppendLine($"Tracking events: {trk.sends} sends judged · {trk.pass} passed · {trk.fail} failed" + (trk.extra > 0 ? $" · {trk.extra} extra" : "") + (trk.notSent > 0 ? $" · {trk.notSent} expected but never sent" : "") +
                    (QASpecs.Tracking != null ? $" · not sent in this run: {string.Join(", ", Suites.Tracking.TrackingPlay.NotChecked(QASpecs.Tracking, run.tests.Where(t => t.expectedResult == null).SelectMany(t => t.tracking ?? new List<ValRow>())).Select(n => n.ev).DefaultIfEmpty("none"))}" : ""));
            var lvl = LevelCounts(run);
            if (lvl.levels > 0) sb.AppendLine($"Levels: {lvl.levels} played · {lvl.won} won · {lvl.failed} failed" + (lvl.skipped > 0 ? $" · {lvl.skipped} skipped" : ""));
            var res = run.tests.Where(t => t.resume != null && t.expectedResult == null).ToList();
            if (res.Count > 0) sb.AppendLine($"Saved progress: {res.Count} checked · {res.Count(t => t.result == "PASS")} came back as they were · {res.Count(t => t.result == "FAIL" || t.result == "INCOMPLETE")} failed");
            var lc = run.tests.Where(t => t.levelCase != null && t.expectedResult == null).ToList();
            if (lc.Count > 0) sb.AppendLine($"Level cases: {lc.Count} played · {lc.Count(t => t.result == "PASS")} passed · {lc.Count(t => t.result == "FAIL" || t.result == "INCOMPLETE")} failed" + (lc.Any(t => t.result == "SKIPPED") ? $" · {lc.Count(t => t.result == "SKIPPED")} skipped" : ""));
            var helped = run.tests.Where(t => t.helper != null).ToList();
            if (helped.Count > 0) sb.AppendLine("Outside steps: " + string.Join("; ", helped.Select(t => $"{t.id} ({t.tier}): {t.helper}")));
            sb.AppendLine(EnvLine(run, env));
            return sb.ToString();
        }

        /// The tests' tracking sends (planted ones and controls left out): judged, passed, failed, extra (not in the expected
        /// results), and expected events of a played test-case step that never came.
        internal static (int sends, int pass, int fail, int extra, int notSent) TrackingCounts(RunRecord run)
        {
            var real = run.tests.Where(t => t.expectedResult == null).ToList();
            var rows = real.SelectMany(t => t.tracking ?? new List<ValRow>()).Where(r => !r.planted).ToList();
            var notSent = real.Where(t => t.trackingCase != null).Sum(t => TrackingCaseRecord.NotSent(t.trackingCase.notSeen).Count);
            return (rows.Count, rows.Count(r => r.verdict == "PASS"), rows.Count(r => r.verdict == "FAIL"), rows.Count(r => r.verdict == "UNEXPECTED"), notSent);
        }

        /// A saved-progress row in words: its own, or the test's failure / skip reason when the row has no problem of its own.
        internal static string ResumeSays(TestRecord t)
        {
            if (string.IsNullOrEmpty(t.failure) || t.result == "PASS") return Suites.Resume.ResumeRun.Says(t.resume);
            // skipped, or stopped before anything was read: the test's own reason says more
            if (t.result == "SKIPPED" || (t.resume.before == null && t.resume.stopped == null)) return t.failure;
            return Suites.Resume.ResumeRun.Problems(t.resume).Count > 0 ? Suites.Resume.ResumeRun.Says(t.resume) : t.failure;
        }

        /// The levels the tests played (the planted control left out): played, won (the test passed), failed, skipped.
        internal static (int levels, int won, int failed, int skipped) LevelCounts(RunRecord run)
        {
            var real = run.tests.Where(t => t.expectedResult == null && t.level != null).ToList();
            return (real.Count, real.Count(t => t.result == "PASS"), real.Count(t => t.result == "FAIL" || t.result == "INCOMPLETE"), real.Count(t => t.result == "SKIPPED"));
        }

        /// The last line of every Summary Card: service environments, obfuscation and probe self-tests.
        internal static string EnvLine(RunRecord run, JObject env)
        {
            var services = env["services"];
            var probesOk = run.probes.Count(p => p.selfTest == "PASS");
            var probesRun = run.probes.Count(p => p.selfTest != "SKIPPED");
            string Tick(bool? ok) => ok == null ? "?" : ok.Value ? "✓" : "✗";
            bool? fb = services["firebaseIsDev"]?.Type == JTokenType.Boolean ? (bool?)services["firebaseIsDev"] : null;
            var adj = (string)services["adjustEnv"]; var iap = (string)services["iapReceiptEnv"];
            return $"Env: Firebase {(fb == null ? "?" : fb.Value ? "dev ✓" : "PROD ✗")} · Adjust {adj ?? "?"} {Tick(adj == null || adj == "unknown" ? (bool?)null : adj == "sandbox")} · IAP receipt {iap ?? "?"} {Tick(iap == null || iap == "unknown" ? (bool?)null : iap == "dev")} · Ads {(services["adsOn"]?.Type == JTokenType.Boolean && !(bool)services["adsOn"] ? "off" : (string)services["adMode"] ?? "?")} · IAP {services["iapMode"] ?? "?"} · Obfuscated {Tick((bool?)env["app"]["obfuscated"])} · Probes {probesOk}/{probesRun} {(probesOk == probesRun ? "✓" : "✗")}";
        }

        static string SuiteName(string suite)
        {
            switch ((suite ?? "").ToUpperInvariant())
            {
                case "FLOW": return "Flow & ads"; case "IAP": return "In-app purchases"; case "LVL": return "Level completion";
                case "REG": return "Saved progress"; case "TRK": return "Tracking events"; case "CONTRACT": return "Contract & non-invasiveness";
                case "SELF": return "SDK self-test"; case "VAL": return "Live Validator"; default: return suite;
            }
        }

        // ---------------------------------------------------------------- html (REPORT_FORMATS 2.2 order)
        internal static string E(object s) => WebUtility.HtmlEncode(s?.ToString() ?? "");

        static string Html(RunRecord run, JObject env, string summary, IReportModule module)
        {
            var color = run.result == "PASS" ? "#1b7f3b" : run.result == "ABORTED" || run.result == "INCOMPLETE" ? "#8a6d00" : "#b3261e";
            var sb = new StringBuilder();
            sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
            sb.Append($"<title>{E(run.runId)}</title><style>body{{font:14px/1.45 -apple-system,Segoe UI,Roboto,sans-serif;margin:0;color:#1d1d1f;background:#fafafa}}");
            sb.Append("main{max-width:1100px;margin:auto;padding:16px}h1{font-size:20px;margin:0}h2{font-size:16px;margin:24px 0 8px}");
            sb.Append($".banner{{background:{color};color:#fff;padding:14px 16px}}pre{{white-space:pre-wrap;background:#fff;border:1px solid #ddd;padding:10px;border-radius:6px}}");
            sb.Append("table{border-collapse:collapse;width:100%;background:#fff}td,th{border:1px solid #ddd;padding:4px 6px;text-align:left;vertical-align:top}th{background:#f0f0f0}");
            sb.Append(".PASS{color:#1b7f3b}.FAIL,.ASSIST_TIMEOUT,.FLAKY,.INCOMPLETE{color:#b3261e;font-weight:600}.KNOWN{color:#8a6d00;font-weight:600}.SKIPPED{color:#666}");
            sb.Append(".finding{background:#fff;border-left:4px solid #b3261e;padding:8px 12px;margin:8px 0}code{background:#eee;padding:0 3px}</style></head><body>");
            sb.Append($"<div class=\"banner\"><h1>{E(SuiteName(run.suite))} · {E(run.result)}</h1><div>{E(run.runId)}{(run.abortReason != null ? " · ABORTED: " + E(run.abortReason) : "")}</div></div><main>");
            sb.Append("<h2>Summary</h2><pre>").Append(E(summary)).Append("</pre>");

            sb.Append("<h2>Environment</h2><table>");
            foreach (var section in new[] { "app", "device", "services" })
                foreach (var p in ((JObject)env[section]).Properties())
                    sb.Append($"<tr><th>{E(section)}.{E(p.Name)}</th><td>{E(p.Value.Type == JTokenType.Object || p.Value.Type == JTokenType.Array ? p.Value.ToString(Formatting.None) : p.Value.ToString())}</td></tr>");
            sb.Append("</table>");

            if (module != null) return sb.Append(module.Html(run) ?? "").Append(Tail(run)).ToString();

            // WP-AUTO step 3b: each feature level by level, in words ("level 2: locked ✓ · level 3: usable ✓")
            var unl = run.tests.SelectMany(t => t.unlocks ?? new List<ValUnlockRow>()).Where(r => !r.planted).ToList();
            if (unl.Count > 0)
            {
                sb.Append("<h2>Feature unlocks</h2><table><tr><th>Feature</th><th>Level by level (expected)</th><th>Result</th></tr>");
                foreach (var g in unl.GroupBy(r => r.feature))
                {
                    var levels = string.Join(" · ", g.OrderBy(r => r.level).Select(r => $"level {r.level}: {r.expected} {(r.verdict == "PASS" ? "✓" : r.verdict == "FAIL" ? "✗" : "–")}"));
                    var res = g.All(r => r.verdict == "PASS") ? "Passed" : string.Join("<br>", g.Where(r => r.verdict != "PASS").Select(r =>
                        $"{E(QAWords.Verdict(r.verdict))} at level {r.level}: {E(r.verdict == "FAIL" ? $"the game rule says {r.code}, the screen shows {r.screen ?? "nothing"}" : r.detail)}"));
                    var cls = g.Any(r => r.verdict == "FAIL") ? "FAIL" : g.All(r => r.verdict == "PASS") ? "PASS" : "SKIPPED";
                    sb.Append($"<tr><td>{E(QAWords.Feature(g.Key))}</td><td>{E(levels)}</td><td class=\"{cls}\">{(cls == "PASS" ? "Passed" : res)}</td></tr>");
                }
                sb.Append("</table>");
            }

            // WP-AUTO step 3c (D-070): every send the tests judged, as the Live Check lists them; then each test case's steps
            var trk = run.tests.SelectMany(t => t.tracking ?? new List<ValRow>()).Where(r => !r.planted).OrderBy(r => r.seq).ToList();
            if (trk.Count > 0)
            {
                sb.Append("<h2>Tracking events</h2><table><tr><th>#</th><th>Test</th><th>Event</th><th>Verdict</th><th>Step</th><th>Parameters sent</th><th>Checks (failed first)</th></tr>");
                foreach (var r in trk)
                {
                    var checks = r.checks.OrderBy(k => k.verdict == "FAIL" ? 0 : k.verdict == "WARN" ? 1 : 2)
                        .Select(k => $"<span class=\"{E(k.verdict)}\">{E(k.verdict)}</span> {E(k.param)}: rule <code>{E(k.rule)}</code> expected {E(k.expected)}, actual {E(k.actual)} <small>{E(k.source)}{(k.row != null && (k.source == null || !k.source.Contains(k.row)) ? " · " + E(k.row) : "")}</small>");
                    var extra = (r.unexpected.Count > 0 ? $"<br><span class=\"KNOWN\">UNEXPECTED</span> {E(string.Join(", ", r.unexpected))}" : "") + (r.note != null ? $"<br><small>{E(r.note)}</small>" : "");
                    sb.Append($"<tr><td>{r.seq}</td><td>{E(r.test)}</td><td>{E(r.@event)}</td><td class=\"{E(r.verdict)}\">{E(r.verdict)}</td><td>{E(r.step)}</td><td><code>{E(JsonConvert.SerializeObject(r.@params))}</code></td><td>{string.Join("<br>", checks)}{extra}</td></tr>");
                }
                sb.Append("</table>");
            }
            foreach (var t in run.tests.Where(t => t.trackingCase != null && t.expectedResult == null))
            {
                var tc = t.trackingCase;
                sb.Append($"<h2>Test case {E(tc.id)}: {E(tc.title)}</h2><p>Start state {E(tc.startState)} · {E(t.result)}</p><table><tr><th>Step</th><th>Action</th><th>Status</th><th>Events</th><th>Step checks</th></tr>");
                foreach (var st in tc.steps)
                    sb.Append($"<tr><td>{E(st.step)}</td><td>{E(st.action)}<br><small>{E(st.row)}</small></td><td>{E(st.status)}<br><small>{E(st.closedHow)}</small></td><td>{E(string.Join(", ", st.events.Select(kv => $"{kv.Key} #{kv.Value.seq}")))}</td>" +
                              $"<td>{string.Join("<br>", st.checks.Select(k => $"<span class=\"{E(k.verdict)}\">{E(k.verdict)}</span> {E(k.expected)}: {E(k.actual)}"))}</td></tr>");
                sb.Append("</table>");
                foreach (var (step, action, ev) in TrackingCaseRecord.NotSent(tc.notSeen)) sb.Append($"<p class=\"FAIL\">Step {E(step)} ({E(action)}): {E(ev)} was never sent</p>");
            }

            // WP-AUTO step 3d (D-071): one row per level, in words
            var lv = run.tests.Where(t => t.level != null && t.expectedResult == null).ToList();
            if (lv.Count > 0)
            {
                sb.Append("<h2>Levels</h2><table><tr><th>Level</th><th>Result</th><th>What happened</th><th>s</th></tr>");
                foreach (var t in lv)
                    sb.Append($"<tr><td>{t.level.level}</td><td class=\"{E(t.result)}\">{E(t.result)}</td><td>{E(Suites.Levels.LevelRun.Says(t.level, t.result, t.failure))}</td><td>{t.level.seconds.ToString("0.0", CultureInfo.InvariantCulture)}</td></tr>");
                sb.Append("</table>");
            }

            // WP-AUTO step 3e (D-074): before and after leaving, in words
            var rs = run.tests.Where(t => t.resume != null && t.expectedResult == null).ToList();
            if (rs.Count > 0)
            {
                sb.Append("<h2>Saved progress</h2><table><tr><th>Test</th><th>Result</th><th>Before leaving</th><th>After coming back</th><th>What happened</th></tr>");
                foreach (var t in rs)
                    sb.Append($"<tr><td>{E(t.id)}<br><small>{E(t.tier)}{(t.helper != null ? " · " + E(t.helper) : "")}</small></td><td class=\"{E(t.result)}\">{E(t.result)}</td><td>{E(t.resume.before)}</td><td>{E(t.resume.after)}</td><td>{E(ResumeSays(t))}</td></tr>");
                sb.Append("</table>");
            }

            // WP-AUTO step 4b-c: the Level cases, one row per fact
            var lcr = run.tests.Where(t => t.levelCase != null && t.expectedResult == null).ToList();
            if (lcr.Count > 0)
            {
                sb.Append("<h2>Level cases</h2><table><tr><th>Case</th><th>Result</th><th>When</th><th>Check</th><th>Expected</th><th>Seen</th></tr>");
                foreach (var t in lcr)
                {
                    var rows = t.levelCase.checks.Count == 0 ? new List<LevelCaseCheckRecord> { new LevelCaseCheckRecord { actual = Suites.Levels.LevelCaseRun.Says(t.levelCase, t.result, t.failure) } } : t.levelCase.checks;
                    for (int i = 0; i < rows.Count; i++)
                        sb.Append($"<tr><td>{(i == 0 ? E(t.id) + "<br><small>level " + t.levelCase.level + "</small>" : "")}</td><td class=\"{E(i == 0 ? t.result : rows[i].verdict)}\">{E(i == 0 ? t.result : rows[i].verdict)}</td><td>{E(rows[i].when)}</td><td>{E(rows[i].check)}<br><small>{E(rows[i].row)}</small></td><td>{E(rows[i].expectedWords)}</td><td class=\"{E(rows[i].verdict)}\">{E(rows[i].actual)}</td></tr>");
                    if (t.result != "PASS") sb.Append($"<tr><td></td><td colspan=\"5\">{E(Suites.Levels.LevelCaseRun.Says(t.levelCase, t.result, t.failure))}</td></tr>");
                }
                sb.Append("</table>");
            }

            sb.Append("<h2>Results</h2><table><tr><th>Test</th><th>Title</th><th>Tier</th><th>Input</th><th>Fixture</th><th>Result</th><th>ms</th><th>Known issue</th><th>First failure</th></tr>");
            foreach (var t in run.tests)
            {
                var control = t.expectedResult == null ? "" : t.controlMatched ? $" <small>(control: expected {E(t.expectedResult)} ✓)</small>" : $" <small>(control: expected {E(t.expectedResult)} ✗)</small>";
                sb.Append($"<tr><td>{E(t.id)}</td><td>{E(t.title)}</td><td>{E(t.tier)}</td><td>{E(t.input)}</td><td>{E(t.fixture)}</td><td class=\"{E(t.result)}\">{E(t.result)}{control}</td><td>{t.durationMs}</td><td>{E(t.knownIssue)}</td><td>{E(t.failure)}</td></tr>");
            }
            sb.Append("</table>");

            sb.Append("<h2>Module</h2><p>No module section for this suite yet.</p>");

            var withFinding = run.tests.Where(t => t.finding != null).ToList();
            sb.Append("<h2>Failures</h2>");
            if (withFinding.Count == 0) sb.Append("<p>None.</p>");
            foreach (var t in withFinding)
            {
                var f = t.finding;
                sb.Append($"<div class=\"finding\"><b>{E(f.id)} · {E(f.title)}</b>{(t.expectedResult != null ? " <small>(negative control)</small>" : "")}<br>Test {E(t.id)} · Run {E(run.runId)} · Result {E(t.result)}<br>");
                if (f.preconditions.Count > 0) sb.Append("Preconditions: ").Append(E(string.Join("; ", f.preconditions))).Append("<br>");
                if (f.repro.Count > 0) sb.Append("Steps to reproduce:<br>").Append(string.Join("<br>", f.repro.Select(r => "&nbsp;&nbsp;" + E(r)))).Append("<br>");
                if (f.expected != null) sb.Append($"Expected: {E(f.expected)} (source: {E(f.source)})<br>");
                sb.Append($"Actual: {E(f.actual)}<br>");
                sb.Append($"Evidence: {E(string.Join(", ", f.screenshots))} · log.txt seq {f.logLines[0]}–{f.logLines[1]}{(f.eventSeq.Count > 0 ? " · events.jsonl seq " + string.Join(",", f.eventSeq) : "")}");
                foreach (var s in f.screenshots) sb.Append($"<br><img src=\"{E(s)}\" style=\"max-width:260px;border:1px solid #ccc;margin-top:6px\">");
                sb.Append("</div>");
            }

            return sb.Append(Tail(run)).ToString();
        }

        /// Probes, errors and files: the end of every report.html.
        static string Tail(RunRecord run)
        {
            var sb = new StringBuilder();
            sb.Append("<h2>Probes</h2><table><tr><th>Probe</th><th>Self-test</th><th>Detail</th></tr>");
            foreach (var p in run.probes) sb.Append($"<tr><td>{E(p.name)}</td><td class=\"{E(p.selfTest)}\">{E(p.selfTest)}</td><td>{E(p.detail)}</td></tr>");
            sb.Append("</table>");

            sb.Append("<h2>Unexpected errors</h2>");
            if (run.unexpectedErrors.Count == 0) sb.Append("<p>None.</p>");
            else { sb.Append("<table><tr><th>Message</th><th>Count</th><th>First test</th></tr>"); foreach (var e in run.unexpectedErrors) sb.Append($"<tr><td>{E(e.message)}</td><td>{e.count}</td><td>{E(e.firstTest)}</td></tr>"); sb.Append("</table>"); }
            if (run.allowlistedErrors.Count > 0) sb.Append("<p>Allowlisted: ").Append(E(string.Join(" · ", run.allowlistedErrors.Select(e => $"{e.message} ×{e.count}")))).Append("</p>");

            sb.Append("<h2>Artifacts</h2><ul>");
            foreach (var a in run.artifacts) sb.Append($"<li><a href=\"{E(a)}\">{E(a)}</a></li>");
            sb.Append("</ul></main></body></html>");
            return sb.ToString();
        }

        /// Keeps the newest `keep` run folders (RULES R3.2 retention); deletes only QA-owned run folders.
        public static void Prune(string runsRoot, int keep)
        {
            try
            {
                if (!Directory.Exists(runsRoot)) return;
                var old = new DirectoryInfo(runsRoot).GetDirectories().OrderByDescending(d => d.CreationTimeUtc).Skip(keep);
                foreach (var d in old) { d.Delete(true); QALog.Info("report", "pruned old run " + d.Name); }
            }
            catch (Exception e) { QALog.Warn("report", "prune failed: " + e.Message); }
        }
    }
}
