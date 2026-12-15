#if QA_AUTOMATION
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Newtonsoft.Json;

namespace QA.Automation.UnitTests.Scanner
{
    /// REPORT_FORMATS section 11.1: scan_report.json (qa-scan/1.0), scan_report.md, scan_report.html, code_facts.json.
    public static class ScanReport
    {
        static readonly UTF8Encoding s_utf8 = new UTF8Encoding(false);

        public static void Write(ScanResult r, CodeFacts facts, string folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "code_facts.json"), JsonConvert.SerializeObject(facts, Formatting.Indented), s_utf8);
            File.WriteAllText(Path.Combine(folder, "scan_report.json"), JsonConvert.SerializeObject(r, Formatting.Indented), s_utf8);
            File.WriteAllText(Path.Combine(folder, "scan_report.md"), Markdown(r, facts), s_utf8);
            File.WriteAllText(Path.Combine(folder, "scan_report.html"), Html(r, facts), s_utf8);
        }

        public static string SummaryLine(ScanResult r)
        {
            var ex = r.expectations;
            int fail = ex.Count(e => e.verdict == ScanVerdict.Fail), nf = ex.Count(e => e.verdict == ScanVerdict.NotFound);
            int known = ex.Count(e => e.verdict != ScanVerdict.Pass && e.known != null);
            return $"Expectations {ex.Count}: PASS {ex.Count(e => e.verdict == ScanVerdict.Pass)} · FAIL {fail} · NOT FOUND {nf}"
                   + (known > 0 ? $" ({known} known: {string.Join(", ", ex.Where(e => e.known != null && e.verdict != ScanVerdict.Pass).Select(e => e.known).Distinct())})" : "")
                   + $" · checked by value {ex.Count(e => e.checkedAs == "value")}, presence {ex.Count(e => e.checkedAs == "presence")}, exists {ex.Count(e => e.checkedAs == "exists")}"
                   + (r.toCheck.Count > 0 ? $" · values from the code still to check {r.toCheck.Count}" : "")
                   + (r.notTested.Count > 0 ? $" · unticked (not tested) {r.notTested.Count}" : "")
                   + (r.gameMap != null ? $" · game map {r.gameMap["entries"] - r.gameMap["unresolved"]}/{r.gameMap["entries"]} entries exist, the draft from the code found {r.gameMap["found"]} of {r.gameMap["total"]} ({r.gameMap["percent"]} %)" : "");
        }

        static string Cell(string s) => (s ?? "").Replace("|", "/").Replace("\n", "\\n").Replace("\r", "");
        static string Short(string where) { if (where == null) return ""; var i = where.LastIndexOf('/'); return i >= 0 ? where.Substring(i + 1) : where; }

        static string Markdown(ScanResult r, CodeFacts f)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"# Code Scanner - {r.result} · {r.game} · commit {r.commit} · Unity {r.unity} · {r.generatedUtc}");
            sb.AppendLine(SummaryLine(r));
            sb.AppendLine(ControlsLine(r) + $" · instrument checks {r.checks.Count(c => c.ok)}/{r.checks.Count} OK");
            sb.AppendLine("Specs: " + string.Join(" · ", r.specs.Select(s => $"{s.name} r{s.revision} (sha {s.sha}, {s.source})")));
            sb.AppendLine("Game files changed in the working tree (seeded bugs): " + (r.seeds.Count == 0 ? "none" : string.Join(", ", r.seeds)));
            sb.AppendLine();
            sb.AppendLine("PASS = the code agrees. FAIL = the code disagrees (both sides are named). NOT FOUND = the code doesn't have it.");
            sb.AppendLine("Checked by: value = a literal or constant in the code was compared with the rule; presence = the code sends it, but the value is only known when the game runs (the Live Validator and WP-U2 judge it); exists = only that it is in the code.");
            sb.AppendLine();
            var bad = r.expectations.Where(e => e.verdict != ScanVerdict.Pass).ToList();
            sb.AppendLine($"## Disagreements ({bad.Count})");
            if (bad.Count == 0) sb.AppendLine("None.");
            else
            {
                sb.AppendLine("| Verdict | Expectation | Row | Expected | Code | Why | Where | Known |");
                sb.AppendLine("|---|---|---|---|---|---|---|---|");
                foreach (var e in bad)
                    sb.AppendLine($"| {e.Verdict} | {Cell(e.what)} | {e.spec} r{e.revision} {Cell(e.row)} | {Cell(e.expected)} | {Cell(e.code)} | {Cell(e.detail)} | {Cell(string.Join(", ", e.where.Take(4).Select(Short)))} | {e.known ?? ""} |");
            }
            sb.AppendLine();
            sb.AppendLine($"## Every expectation ({r.expectations.Count})");
            sb.AppendLine("| # | Verdict | Checked | Expectation | Row | Expected | Code | Where |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|");
            int n = 0;
            foreach (var e in r.expectations)
                sb.AppendLine($"| {++n} | {e.Verdict}{(e.known != null && e.verdict != ScanVerdict.Pass ? " (" + e.known + ")" : "")} | {e.checkedAs} | {Cell(e.what)} | {e.spec} r{e.revision} {Cell(e.row)} | {Cell(e.expected)} | {Cell(e.code)} | {Cell(string.Join(", ", e.where.Take(3).Select(Short)))} |");
            sb.AppendLine();
            sb.AppendLine("## Controls (planted disagreements; each must be caught)");
            sb.AppendLine("| Control | Planted | Expected | Got | OK |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var c in r.controls) sb.AppendLine($"| {c.name} | {Cell(c.planted)} | {c.expected} | {Cell(c.actual)} | {ControlMark(c)} |");
            sb.AppendLine();
            sb.AppendLine("## Instrument checks");
            foreach (var c in r.checks) sb.AppendLine($"- {(c.ok ? "OK" : "FAIL")} {c.name}: {c.detail}");
            if (r.roslynProbe != null) sb.AppendLine($"- (S12) Roslyn probe: {r.roslynProbe}");
            sb.AppendLine();
            sb.AppendLine($"## In the code but not in the specs ({r.unexpected.Count}, for the owner to decide)");
            foreach (var u in r.unexpected) sb.AppendLine("- " + u);
            sb.AppendLine();
            sb.AppendLine("## Code facts");
            sb.AppendLine($"Files {f.filesParsed} (unparsed {f.unparsed.Count}) · tracking sites {f.tracking.Count} (+{f.forwarders} forwarders) · constants {f.constants.Count} (compiled = source {f.crossCheck.agree}/{f.crossCheck.constants}) · PlayerPrefs calls {f.prefs.Count} · buttons {f.buttons.Count} · click listeners in code {f.listeners.Count} · products {f.products.Count} · levels {f.levels.Count} · chapters {f.chapters.Count}. Every fact with its file:line: `code_facts.json`.");
            foreach (var u in f.unparsed) sb.AppendLine($"- UNPARSED {u.where}: {u.what}");
            return sb.ToString();
        }

        static string H(string s) => WebUtility.HtmlEncode(s ?? "");

        // kit 0.2.0: a control with nothing to plant on (this game has no row of its kind) is NOT RUN, not a miss
        static string ControlMark(ControlResult c) => c.matched ? "OK" : c.id == null ? "NOT RUN" : "MISMATCH";
        static string ControlsLine(ScanResult r)
        {
            var ran = r.controls.Where(c => c.id != null).ToList();
            return $"Controls {ran.Count(c => c.matched)}/{ran.Count} OK" + (ran.Count < r.controls.Count ? $" ({r.controls.Count - ran.Count} not run)" : "");
        }

        static string Html(ScanResult r, CodeFacts f)
        {
            var sb = new StringBuilder();
            var color = r.result == "PASS" ? "#1b7f3b" : "#b3261e";
            sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>Code Scanner ").Append(H(r.generatedUtc)).Append("</title><style>")
              .Append("body{font:14px/1.45 Segoe UI,Roboto,sans-serif;margin:0;background:#fafafa;color:#222}main{max-width:1300px;margin:auto;padding:16px}")
              .Append(".banner{background:").Append(color).Append(";color:#fff;padding:14px 16px}table{border-collapse:collapse;width:100%;background:#fff;margin:8px 0 18px}")
              .Append("td,th{border:1px solid #ddd;padding:4px 6px;text-align:left;vertical-align:top}th{background:#f0f0f0}.PASS,.OK{color:#1b7f3b}.FAIL,.MISMATCH{color:#b3261e;font-weight:600}")
              .Append(".NOT_FOUND{color:#9a6700;font-weight:600}.NOT_RUN{color:#666}small{color:#666}code{font-size:12px}</style></head><body>");
            sb.Append("<div class=\"banner\"><h1 style=\"margin:0;font-size:20px\">Code Scanner | ").Append(H(r.result)).Append("</h1><div>")
              .Append(H($"{r.game} · commit {r.commit} · Unity {r.unity} · {r.generatedUtc}")).Append("</div></div><main>");
            sb.Append("<p>").Append(H(SummaryLine(r))).Append("<br>").Append(H(ControlsLine(r) + $" · instrument checks {r.checks.Count(c => c.ok)}/{r.checks.Count} OK")).Append("<br>")
              .Append(H("Specs: " + string.Join(" · ", r.specs.Select(s => $"{s.name} r{s.revision} (sha {s.sha})")))).Append("<br>")
              .Append(H("Seeded game changes: " + (r.seeds.Count == 0 ? "none" : string.Join(", ", r.seeds)))).Append("</p>");
            sb.Append("<p><small>PASS = the code agrees · FAIL = the code disagrees · NOT FOUND = the code doesn't have it. Checked by value = compared with a literal or constant in the code; presence = sent, value known only at runtime (Live Validator, WP-U2); exists = only that it is in the code.</small></p>");
            sb.Append("<h2>Expectations</h2><table><tr><th>#</th><th>Verdict</th><th>Checked</th><th>Expectation</th><th>Row</th><th>Expected</th><th>Code</th><th>Why</th><th>Where</th></tr>");
            int n = 0;
            foreach (var e in r.expectations.OrderBy(e => e.verdict == ScanVerdict.Pass ? 1 : 0))
                sb.Append("<tr><td>").Append(++n).Append("</td><td class=\"").Append(e.Verdict.Replace(' ', '_')).Append("\">").Append(H(e.Verdict)).Append(e.known != null && e.verdict != ScanVerdict.Pass ? "<br><small>known " + H(e.known) + "</small>" : "")
                  .Append("</td><td>").Append(H(e.checkedAs)).Append("</td><td>").Append(H(e.what)).Append("</td><td><small>").Append(H(e.spec + " r" + e.revision + " " + e.row)).Append("</small></td><td>").Append(H(e.expected))
                  .Append("</td><td>").Append(H(e.code)).Append("</td><td>").Append(H(e.detail)).Append("</td><td><small>").Append(string.Join("<br>", e.where.Take(5).Select(w => "<code>" + H(w) + "</code>"))).Append("</small></td></tr>");
            sb.Append("</table><h2>Controls</h2><table><tr><th>Control</th><th>Planted</th><th>Expected</th><th>Got</th><th></th></tr>");
            foreach (var c in r.controls)
                sb.Append("<tr><td>").Append(H(c.name)).Append("</td><td>").Append(H(c.planted)).Append("</td><td>").Append(H(c.expected)).Append("</td><td>").Append(H(c.actual))
                  .Append("</td><td class=\"").Append(ControlMark(c).Replace(' ', '_')).Append("\">").Append(ControlMark(c)).Append("</td></tr>");
            sb.Append("</table><h2>Instrument checks</h2><ul>");
            foreach (var c in r.checks) sb.Append("<li class=\"").Append(c.ok ? "OK" : "FAIL").Append("\">").Append(c.ok ? "OK " : "FAIL ").Append(H(c.name)).Append(": ").Append(H(c.detail)).Append("</li>");
            if (r.roslynProbe != null) sb.Append("<li>(S12) Roslyn probe: ").Append(H(r.roslynProbe)).Append("</li>");
            sb.Append("</ul><h2>In the code but not in the specs</h2><ul>");
            foreach (var u in r.unexpected) sb.Append("<li>").Append(H(u)).Append("</li>");
            sb.Append("</ul><p><small>").Append(H($"Facts: files {f.filesParsed} (unparsed {f.unparsed.Count}) · tracking sites {f.tracking.Count} · constants {f.constants.Count} · PlayerPrefs calls {f.prefs.Count} · buttons {f.buttons.Count} · products {f.products.Count} · levels {f.levels.Count} · chapters {f.chapters.Count} — every fact with its file:line is in code_facts.json"))
              .Append("</small></p></main></body></html>");
            return sb.ToString();
        }
    }
}
#endif
