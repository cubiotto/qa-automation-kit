using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace QA.Automation
{
    /// The Live Validator session report (REPORT_FORMATS section 10): summary card, verdict counts, and the module
    /// with every judged event, the scenario steps, NOT SEEN, UNEXPECTED and the expectations used (10.4).
    public sealed class ValidationReport : IReportModule
    {
        readonly ValSessionData _s;
        readonly ValidationEngine _e;
        readonly UnlockCheckpoints _u;                                        // WP-V4: the session's unlock rows (from the journal)
        public ValidationReport(ValSessionData session, ValidationEngine engine)
        {
            _s = session; _e = engine;
            _u = new UnlockCheckpoints(null, null);
            _u.Restore(session.unlocks ?? new UnlockEngineState());
        }

        public string ReportType => "validation";
        static string E(object o) => ReportWriter.E(o);
        IEnumerable<ValRow> Real => _e.Rows.Where(r => !r.planted);

        /// Tracking and unlock verdicts together (the card's "Expectations" line).
        ValCounts All()
        {
            var c = _e.Counts(); var u = _u.Counts(); var r = QALiveResume.Counts(_s);   // step 4b-d: Saved progress rows count too
            var g = GameRulesEngine.Count(_s.rules);                                         // step 4b-e: game rules too
            return new ValCounts { pass = c.pass + u.pass + r.pass + g.pass, fail = c.fail + u.fail + r.fail + g.fail, pending = c.pending + u.pending, notSeen = c.notSeen + u.notSeen + g.notSeen,
                                   unexpected = c.unexpected, warn = c.warn, skipped = c.skipped + u.skipped };
        }

        public JObject Counts(RunRecord run)
        {
            var c = All(); var u = _u.Counts();
            return new JObject
            {
                ["pass"] = c.pass, ["fail"] = c.fail, ["pending"] = c.pending, ["notSeen"] = c.notSeen, ["unexpected"] = c.unexpected,
                ["warn"] = c.warn, ["skipped"] = c.skipped, ["events"] = Real.Count(), ["planted"] = _e.Rows.Count(r => r.planted) + _u.Rows.Count(r => r.planted),
                ["unlocks"] = new JObject { ["checks"] = _u.Rows.Count(r => !r.planted), ["pass"] = u.pass, ["fail"] = u.fail, ["pending"] = u.pending, ["skipped"] = u.skipped, ["notSeen"] = u.notSeen },
                ["rules"] = new JObject { ["checks"] = (_s.rules ?? new List<ValRuleRow>()).Count(r => !r.planted), ["pass"] = GameRulesEngine.Count(_s.rules).pass, ["fail"] = GameRulesEngine.Count(_s.rules).fail, ["notSeen"] = GameRulesEngine.Count(_s.rules).notSeen, ["skipped"] = GameRulesEngine.Count(_s.rules).skipped },   // step 4b-e
                ["controls"] = new JObject { ["total"] = 0, ["matched"] = 0 },
                ["notTested"] = _e.Counts().notTested, ["toCheck"] = ToCheck.Count,          // WP-PICK
            };
        }

        /// WP-PICK (D-063): the values pre-filled from the code that no QA confirmed yet, in the expected results used.
        List<string> ToCheck => _e.Plan?.ToCheck() ?? new List<string>();

        public JObject Module(RunRecord run)
        {
            var s = JsonSerializer.Create(new JsonSerializerSettings { NullValueHandling = NullValueHandling.Include });
            return new JObject
            {
                ["specs"] = JArray.FromObject(_s.specs ?? new List<Dictionary<string, string>>()),
                ["specChanges"] = JArray.FromObject(_s.specChanges ?? new List<ValSpecChange>()),   // WP-V3
                ["scenario"] = _e.Scenario == null ? null : new JObject { ["id"] = _e.Scenario.id, ["title"] = _e.Scenario.title, ["fixture"] = _e.Scenario.fixture, ["steps"] = _e.Steps.Count },
                ["fixture"] = _s.fixture,
                ["start"] = _s.startNeeded == null ? null : new JObject { ["needed"] = _s.startNeeded, ["setUp"] = _s.startSetUp },   // WP-UX F1
                ["selfTest"] = JArray.FromObject(_s.selfTest ?? new List<ProbeRecord>(), s),
                ["tracking"] = JArray.FromObject(_e.Rows, s),
                ["steps"] = JArray.FromObject(_e.Steps, s),
                ["notSeen"] = JArray.FromObject(_e.NotSeen, s),
                ["unexpected"] = JArray.FromObject(_e.Unexpected.ToList(), s),
                ["notTested"] = JArray.FromObject(_e.NotTestedEvents.ToList(), s),          // WP-PICK: quiet, Technical details only
                ["toCheck"] = new JObject { ["count"] = ToCheck.Count, ["items"] = new JArray(ToCheck) },
                ["unlocks"] = JArray.FromObject(_u.Rows, s),                  // WP-V4, section 10.2
                ["unlocksNotSeen"] = JArray.FromObject(_u.NotSeen, s),
                ["iap"] = null,                                               // WP-V5
                // step 4b-d: what was watched (null = everything), what was not (event -> sends), Saved progress while playing
                ["watch"] = _s.watch == null ? null : new JArray(_s.watch),
                ["notWatched"] = new JArray((_s.notWatched ?? new Dictionary<string, int>()).Select(kv => new JObject { ["event"] = kv.Key, ["sends"] = kv.Value, ["topics"] = string.Join("; ", QAWatch.TopicsOf(_e.Plan?.Event(kv.Key))) })),
                ["resume"] = JArray.FromObject(_s.resume ?? new List<ValResumeRow>(), s),
                ["rules"] = JArray.FromObject(_s.rules ?? new List<ValRuleRow>(), s),   // step 4b-e: Game rules while playing
            };
        }

        public string SummaryCard(RunRecord run, JObject env)
        {
            // WP-UX (UX_AUDIT section 3.8): the shared text in the QA words; the codes stay in report.json
            var d = env["device"];
            var c = All();
            var uc = _u.Counts();
            var fails = Real.Where(r => r.verdict == "FAIL").ToList();
            var stepFails = _e.Steps.SelectMany(st => st.checks.Where(k => k.verdict == "FAIL").Select(k => (st, k))).ToList();
            var unlockFails = _u.Rows.Where(r => !r.planted && r.verdict == "FAIL").ToList();
            var problems = fails.Sum(r => r.checks.Count(k => k.verdict == "FAIL")) + stepFails.Count + unlockFails.Count + QALiveResume.Counts(_s).fail + GameRulesEngine.Count(_s.rules).fail;
            var sb = new StringBuilder();
            sb.AppendLine($"# Live Check: {(problems == 0 ? (run.result == "PASS" ? "no problems" : QAWords.Verdict(run.result).ToLowerInvariant()) : QAWords.Plural(problems, "problem"))}");
            var when = DateTime.Parse(run.startedUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime();
            sb.AppendLine($"{(_e.Scenario != null ? QAPanel.ScenarioName(_e.Scenario) : "Free play")} · {when.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)} · {QAWords.Duration(run.durationSec)} · " +
                          $"{Application.productName} {Application.version} ({env["app"]["versionCode"]}) · {d["model"]} ({d["class"]})");
            sb.AppendLine($"{c.pass} checks passed · {c.fail} failed · {c.notSeen} not checked this time" + (c.unexpected > 0 ? $" · {c.unexpected} extra" : "") + (c.pending > 0 ? $" · {c.pending} waiting" : "") + (c.skipped > 0 ? $" · {c.skipped} skipped" : ""));
            sb.AppendLine($"Feature unlocks: {uc.pass} passed" + (uc.fail > 0 ? $" · {uc.fail} failed" : "") + (uc.skipped > 0 ? $" · {uc.skipped} skipped" : "") + (uc.notSeen > 0 ? $" · {uc.notSeen} not checked this time" : ""));
            if (_s.watch != null) sb.AppendLine($"Watched: {QAWatch.Words(_s.watch)}" + ((_s.notWatched?.Count ?? 0) > 0 ? $". Not watched this time: {string.Join(", ", _s.notWatched.Select(kv => kv.Key + " x" + kv.Value))} (not judged)" : ""));
            var rs = (_s.resume ?? new List<ValResumeRow>()).Where(x => !x.planted).ToList();
            if (rs.Count > 0) sb.AppendLine($"Saved progress: {QAWords.Plural(rs.Count, "level")} left and come back to, {rs.Count(x => x.verdict == "PASS")} as they were, {rs.Count(x => x.verdict == "FAIL")} not");
            var gr = (_s.rules ?? new List<ValRuleRow>()).Where(x => !x.planted).ToList();   // step 4b-e
            if (gr.Count > 0)
            {
                var gc = GameRulesEngine.Count(gr);
                sb.AppendLine($"Game rules: {gc.pass} passed" + (gc.fail > 0 ? $" · {gc.fail} failed" : "") + (gc.notSeen > 0 ? $" · {gc.notSeen} not seen" : "") + (gc.skipped > 0 ? $" · {gc.skipped} skipped" : ""));
            }
            if (ToCheck.Count > 0)
                sb.AppendLine($"Values from the code still to check: {ToCheck.Count} (they were copied from the game code; a bug in them passes until a QA checks them)");
            if (_s.startNeeded != null && !_s.startSetUp)
                sb.AppendLine($"Warning: this test case needs {QAWords.StartState(_s.startNeeded)}; the check didn't start from it, so its failures may not be bugs.");
            if (run.abortReason != null) sb.AppendLine("Stopped early: " + run.abortReason);
            var ruleFails = (_s.rules ?? new List<ValRuleRow>()).Where(x => !x.planted && x.verdict == "FAIL").ToList();
            if (fails.Count > 0 || stepFails.Count > 0 || unlockFails.Count > 0 || ruleFails.Count > 0)
            {
                sb.AppendLine("Problems:");
                foreach (var r in fails)
                    foreach (var k in r.checks.Where(k => k.verdict == "FAIL"))
                        sb.AppendLine($"- {r.@event}: {k.param} sent {k.actual}, expected {k.expected} ({QAWords.Clock(r.t)})");
                foreach (var (st, k) in stepFails) sb.AppendLine($"- step {st.step} ({QAWords.StepShort(st.action)}): {k.expected}, but {k.actual}");
                foreach (var r in unlockFails)
                    sb.AppendLine($"- {QAWords.Feature(r.feature)} at level {r.level}: expected {r.expected}, game rule {r.code}, on screen {r.screen ?? "not shown"} ({QAWords.Clock(r.t)})");
                foreach (var r in ruleFails) sb.AppendLine($"- {r.says} ({QAWords.Clock(r.t)})");
            }
            foreach (var ch in _s.specChanges ?? new List<ValSpecChange>())
                sb.AppendLine($"Expected results changed during the check: {QAWords.SpecTitle(ch.name)} at {QAWords.Clock(ch.t)} (later events were checked with the change)");
            if (run.stateRestore != null) sb.AppendLine($"Your game progress after the check: {run.stateRestore}");
            sb.AppendLine($"Technical: session {run.runId}{(_s.fixture != null ? " · fixture " + _s.fixture : "")}{(run.resumedCount > 0 ? $" · resumed {run.resumedCount}x" : "")} · expected results " +
                          string.Join(", ", (_s.specs ?? new List<Dictionary<string, string>>()).Select(x => $"{x["name"]} {x["origin"]}")) +
                          (_e.Counts().notTested > 0 ? $" · not tested (in the game code, not picked): {string.Join(", ", _e.NotTestedEvents.Select(x => $"{x.what} x{x.count}"))}" : "") +
                          (_e.Rows.Any(r => r.planted) || _u.Rows.Any(r => r.planted) ? $" · planted (not counted): {_e.Rows.Count(r => r.planted)} event(s), {_u.Rows.Count(r => r.planted)} unlock check(s)" : ""));
            sb.AppendLine(ReportWriter.EnvLine(run, env));
            return sb.ToString();
        }

        static string Where(ValCheck k) => string.Join(", ", new[] { k.row, k.origin == "scenario" ? "scenario" : null, k.source != null && k.source.Contains("owner") ? "owner" : null }.Where(x => !string.IsNullOrEmpty(x)));

        public string Html(RunRecord run)
        {
            var sb = new StringBuilder();
            sb.Append("<h2>Instrument self-test (RULES R15.11)</h2><table><tr><th>Check</th><th>Result</th><th>Detail</th></tr>");
            foreach (var p in _s.selfTest ?? new List<ProbeRecord>()) sb.Append($"<tr><td>{E(p.name)}</td><td class=\"{E(p.selfTest)}\">{E(p.selfTest)}</td><td>{E(p.detail)}</td></tr>");
            sb.Append("</table>");

            sb.Append("<h2>10.1 Tracking</h2><table><tr><th>#</th><th>t (s)</th><th>Event</th><th>Screen</th><th>Verdict</th><th>Step</th><th>Param checks (failed first)</th></tr>");
            foreach (var r in _e.Rows)
            {
                var checks = r.checks.OrderBy(k => k.verdict == "FAIL" ? 0 : k.verdict == "WARN" ? 1 : 2)
                    .Select(k => $"<span class=\"{E(k.verdict)}\">{E(k.verdict)}</span> {E(k.param)}: rule <code>{E(k.rule)}</code> expected {E(k.expected)}, actual {E(k.actual)}{(k.detail != null ? " (" + E(k.detail) + ")" : "")} <small>{E(k.source)}{(k.row != null && (k.source == null || !k.source.Contains(k.row)) ? " · " + E(k.row) : "")}</small>");
                var extra = (r.unexpected.Count > 0 ? $"<br><span class=\"KNOWN\">UNEXPECTED</span> {E(string.Join(", ", r.unexpected))}" : "") + (r.note != null ? $"<br><small>{E(r.note)}</small>" : "") +
                            (r.screenshot != null ? $"<br><img src=\"{E(r.screenshot)}\" style=\"max-width:220px;border:1px solid #ccc;margin-top:4px\">" : "");
                sb.Append($"<tr><td>{r.seq}</td><td>{ValidationEngine.Num(r.t)}</td><td>{E(r.@event)}{(r.planted ? " <b>PLANTED</b>" : "")}</td><td>{E(r.screen)}</td><td class=\"{E(r.verdict)}\">{E(r.verdict)}</td><td>{E(r.step)}</td><td>{string.Join("<br>", checks)}{extra}</td></tr>");
            }
            if (_e.Rows.Count == 0) sb.Append("<tr><td colspan=\"7\">No tracking event was captured in this session.</td></tr>");
            sb.Append("</table>");
            // WP-PICK: quiet lists, for developers
            if (ToCheck.Count > 0) sb.Append($"<p><b>Values from the code still to check: {ToCheck.Count}</b> ({E(string.Join(", ", ToCheck))}). They were copied from the game code and pass until a QA checks them (D-063).</p>");
            if (_e.NotTestedEvents.Any()) sb.Append($"<p><small>Not tested (in the game code, not picked, or unticked): {E(string.Join(", ", _e.NotTestedEvents.Select(x => $"{x.what} x{x.count}")))}</small></p>");

            if (_e.Scenario != null)
            {
                sb.Append($"<h2>Scenario {E(_e.Scenario.id)}</h2><p>Fixture in the spec: {E(_e.Scenario.fixture ?? "none")} (shown as a precondition, not applied, RULES R15.5)</p>");
                sb.Append("<table><tr><th>Step</th><th>Action</th><th>Status</th><th>Step time (s)</th><th>Events</th><th>Step checks</th></tr>");
                foreach (var st in _e.Steps)
                    sb.Append($"<tr><td>{E(st.step)}</td><td>{E(st.action)}<br><small>{E(st.row)}</small></td><td>{E(st.status)}<br><small>{E(st.closedHow)}</small></td>" +
                              $"<td>{(st.anchorT != null ? ValidationEngine.Num(st.anchorT.Value) + "<br><small>" + E(st.anchorHow) + "</small>" : st.currentT != null ? ValidationEngine.Num(st.currentT.Value) + "<br><small>when it became current</small>" : "")}</td>" +
                              $"<td>{E(string.Join(", ", st.events.Select(kv => $"{kv.Key} #{kv.Value.seq}")))}</td><td>{string.Join("<br>", st.checks.Select(k => $"<span class=\"{E(k.verdict)}\">{E(k.verdict)}</span> {E(k.expected)}: {E(k.actual)}"))}</td></tr>");
                sb.Append("</table>");
            }

            // 10.2 Unlock checkpoints (WP-V4)
            sb.Append("<h2>10.2 Unlock checkpoints</h2><p>Each row compares the expected state (unlock_flow), the game's code state and what was on screen (RULES R15.8).</p>");
            sb.Append("<table><tr><th>t (s)</th><th>Level</th><th>Checkpoint</th><th>Feature</th><th>Expected</th><th>Code state</th><th>On screen</th><th>Verdict</th></tr>");
            foreach (var r in _u.Rows)
                sb.Append($"<tr><td>{ValidationEngine.Num(r.t)}</td><td>{r.level}</td><td>{E(r.checkpoint)}</td><td>{E(r.feature)}{(r.planted ? " <b>PLANTED</b>" : "")}</td>" +
                          $"<td>{E(r.expected)}<br><small>{E(r.row)} {E(r.source)}</small></td><td>{E(r.code)}<br><small>{E(r.codeHow)}</small></td>" +
                          $"<td>{E(r.screen ?? "n/a")}<br><small>{E(r.screenHow)}</small></td><td class=\"{E(r.verdict == "NOT SEEN" ? "SKIPPED" : r.verdict)}\">{E(r.verdict)}{(r.detail != null ? "<br><small>" + E(r.detail) + "</small>" : "")}" +
                          $"{(r.screenshot != null ? $"<br><img src=\"{E(r.screenshot)}\" style=\"max-width:220px;border:1px solid #ccc;margin-top:4px\">" : "")}</td></tr>");
            if (_u.Rows.Count == 0) sb.Append("<tr><td colspan=\"8\">No unlock checkpoint in this session (the gameplay screen was never entered).</td></tr>");
            sb.Append("</table>");
            foreach (var r in _u.Rows.Where(x => x.finding != null))
            {
                var f = r.finding;
                sb.Append($"<div class=\"finding\"><b>{E(f.id)} · {E(f.title)}</b>{(r.planted ? " <small>(planted by qa.val.unlock.plant: not a game finding)</small>" : "")}<br>");
                if (f.preconditions.Count > 0) sb.Append("Preconditions: ").Append(E(string.Join("; ", f.preconditions))).Append("<br>");
                if (f.repro.Count > 0) sb.Append("What happened:<br>").Append(string.Join("<br>", f.repro.Select(x => "&nbsp;&nbsp;" + E(x)))).Append("<br>");
                sb.Append($"Expected: {E(f.expected)} (source: {E(f.source)})<br>Actual: {E(f.actual)}");
                foreach (var shot in f.screenshots) sb.Append($"<br><img src=\"{E(shot)}\" style=\"max-width:260px;border:1px solid #ccc;margin-top:6px\">");
                sb.Append("</div>");
            }

            // step 4b-e: Game rules while playing
            var grs = _s.rules ?? new List<ValRuleRow>();
            if (grs.Count > 0)
            {
                sb.Append("<h2>Game rules</h2><p>When something happened, the value had to change as your rule says, and the readings had to agree: on screen, in the save, stored on the phone, in the event.</p>");
                sb.Append("<table><tr><th>t (s)</th><th>Rule</th><th>When</th><th>Feature</th><th>Before</th><th>Rule says</th><th>On screen</th><th>Save</th><th>Stored</th><th>Event</th><th>Result</th></tr>");
                string V(int? v, string what, ValRuleRow r) => !r.asked.Contains(what) ? "<small>not asked</small>" : v == null ? "<small>none</small>" : r.expected != null && v != r.expected ? $"<b class=\"FAIL\">{v}</b>" : v.ToString();
                foreach (var r in grs)
                    sb.Append($"<tr><td>{ValidationEngine.Num(r.t)}</td><td>{E(r.rule)}<br><small>{E(r.row)}</small></td><td>{E(r.when)}</td><td>{E(r.name)}{(r.planted ? " <b>PLANTED</b>" : "")}</td><td>{E(r.before?.ToString() ?? "?")}</td><td>{E(r.change)}<br><small>{E(r.expectedText)}</small></td>" +
                              $"<td>{V(r.screen, "screen", r)}<br><small>{E(r.screenHow)}</small></td><td>{V(r.save, "save", r)}</td><td>{V(r.stored, "stored", r)}</td><td>{V(r.@event, "event", r)}</td>" +
                              $"<td class=\"{E(r.verdict == "NOT SEEN" ? "SKIPPED" : r.verdict)}\">{E(r.verdict)}<br><small>{E(r.says)}</small>{(r.screenshot != null ? $"<br><img src=\"{E(r.screenshot)}\" style=\"max-width:220px;border:1px solid #ccc;margin-top:4px\">" : "")}</td></tr>");
                sb.Append("</table>");
            }
            sb.Append("<h2>NOT SEEN</h2>");
            // step 4b-d: Saved progress while playing, and what was not watched
            var rs = (_s.resume ?? new List<ValResumeRow>()).Where(x => !x.planted).ToList();
            if (rs.Count > 0)
            {
                sb.Append("<h2>Saved progress</h2><table><tr><th>When</th><th>Result</th><th>Before leaving</th><th>After coming back</th><th>What happened</th></tr>");
                foreach (var r in rs) sb.Append($"<tr><td>{E(ValidationEngine.Num(r.t))} s</td><td class=\"{E(r.verdict)}\">{E(r.verdict)}</td><td>{E(r.before)}</td><td>{E(r.after)}</td><td>{E(r.says)}{(r.screenshot != null ? $"<br><a href=\"{E(r.screenshot)}\">screenshot</a>" : "")}</td></tr>");
                sb.Append("</table>");
            }
            if (_s.watch != null)
            {
                sb.Append($"<h2>Not watched this time</h2><p>Watched: {E(QAWatch.Words(_s.watch))}. These were sent but not judged (neither passed nor failed):</p>");
                if ((_s.notWatched?.Count ?? 0) == 0) sb.Append("<p>None.</p>");
                else { sb.Append("<ul>"); foreach (var kv in _s.notWatched) sb.Append($"<li>{E(kv.Key)} x{kv.Value}</li>"); sb.Append("</ul>"); }
            }
            var notSeen = _e.NotSeen.Concat(_u.NotSeen).ToList();
            if (notSeen.Count == 0) sb.Append("<p>None.</p>");
            else { sb.Append("<ul>"); foreach (var n in notSeen) sb.Append($"<li>{E(n.what)} <small>{E(n.source)}</small></li>"); sb.Append("</ul>"); }
            sb.Append("<h2>UNEXPECTED</h2>");
            var unexpected = _e.Unexpected.ToList();
            if (unexpected.Count == 0) sb.Append("<p>None.</p>");
            else { sb.Append("<ul>"); foreach (var u in unexpected) sb.Append($"<li>{E(u.what)} ×{u.count}</li>"); sb.Append("</ul>"); }

            var findings = _e.Rows.Where(r => r.finding != null).ToList();
            sb.Append("<h2>Failures</h2>");
            if (findings.Count == 0) sb.Append("<p>None.</p>");
            foreach (var r in findings)
            {
                var f = r.finding;
                sb.Append($"<div class=\"finding\"><b>{E(f.id)} · {E(f.title)}</b>{(r.planted ? " <small>(planted by qa.val.plant: not a game finding)</small>" : "")}<br>Session {E(run.runId)} · event #{r.seq} at {ValidationEngine.Num(r.t)} s · screen {E(r.screen)}<br>");
                if (f.preconditions.Count > 0) sb.Append("Preconditions: ").Append(E(string.Join("; ", f.preconditions))).Append("<br>");
                if (f.repro.Count > 0) sb.Append("What happened:<br>").Append(string.Join("<br>", f.repro.Select(x => "&nbsp;&nbsp;" + E(x)))).Append("<br>");
                if (f.expected != null) sb.Append($"Expected: {E(f.expected)} (source: {E(f.source)})<br>");
                sb.Append($"Actual: {E(f.actual)}<br>Params sent: <code>{E(JsonConvert.SerializeObject(r.@params))}</code>");
                foreach (var shot in f.screenshots) sb.Append($"<br><img src=\"{E(shot)}\" style=\"max-width:260px;border:1px solid #ccc;margin-top:6px\">");
                sb.Append("</div>");
            }

            sb.Append("<h2>10.4 Expectations used</h2><table><tr><th>Spec</th><th>Origin</th><th>Version</th><th>Edited by</th><th>sha</th><th>Source</th></tr>");
            foreach (var x in _s.specs ?? new List<Dictionary<string, string>>())
                sb.Append($"<tr><td>{E(x["name"])}</td><td>{E(x["origin"])}</td><td>{E(x["version"])}</td><td>{E(x["editedBy"])}</td><td><code>{E(x["sha"])}</code></td><td>{E(x["source"])}</td></tr>");
            sb.Append("</table><p>10.3 IAP: WP-V5.</p>");
            return sb.ToString();
        }
    }
}
