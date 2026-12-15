using System;
using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace QA.Automation.SelfSuite
{
    // WP-V3 self-tests (RULES R8.2): the expectation editor on an inline plan, saved under a scratch name, so the
    // game's own specs are never touched.

    static class EditScratch
    {
        public const string Name = "qa_selftest_edit";
        public static SpecEdit New() => new SpecEdit("tracking_plan")
        {
            Loader = _ => SpecStore.Text(Name) != null ? JObject.Parse(SpecStore.Text(Name)) : JObject.Parse(SelfPlan.Json),
            Saver = (_, doc, by) => SpecStore.Save(Name, doc, by),
        };
        public static void Cleanup()
        {
            SpecStore.ResetToBaked(Name);
            var hist = Path.Combine(SpecStore.DeviceFolder, "history");
            if (Directory.Exists(hist)) foreach (var f in Directory.GetFiles(hist, Name + ".r*.json")) File.Delete(f);
            SpecStore.Invalidate(Name);
        }
    }

    [QATest("SELF-SPEC-002", "The spec editor sets, adds, removes, stamps the owner and saves with a revision", NeedsEnvironment = false)]
    public sealed class SpecEditRoundTrip : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            EditScratch.Cleanup();
            try
            {
                var e = EditScratch.New(); e.Reload();
                ctx.Step("change a rule by path");
                var err = e.Set("events[game_over].params[context].rule", "in:-1|0|1|2");
                ctx.Assert.Equal(null, err, "set a valid rule", "SpecEdit.Set");
                ctx.Assert.Equal("in:-1|0|1|2", e.Get("events[game_over].params[context].rule"), "rule after set", "SpecEdit.Get");
                ctx.Assert.True(e.Get("events[game_over].params[context].source").StartsWith("owner "), "the edited param's source says owner: " + e.Get("events[game_over].params[context].source"), "RULES R15.3");
                ctx.Assert.Equal("level_abandoned", e.Get("events[game_over].params[context].conditions[#0].when.param"), "a condition read by path", "SpecEdit.Get");
                ctx.Step("add a param, name it, give it a rule; then remove another");
                var np = e.Add("events[game_over].params");
                ctx.Assert.Equal(null, e.Set(np + ".name", "qa_extra"), "rename the new param", "SpecEdit.Set");
                ctx.Assert.Equal(null, e.Set("events[game_over].params[qa_extra].rule", "range:1.."), "rule of the new param", "SpecEdit.Set");
                e.Remove("events[game_over].params[lose_cause]");
                ctx.Assert.True(e.Get("events[game_over].params[lose_cause]").StartsWith("error:"), "lose_cause removed", "SpecEdit.Remove");
                ctx.Assert.True(e.Dirty && e.ValidateAll().Count == 0, "dirty and valid: " + string.Join(" | ", e.ValidateAll()), "SpecEdit.ValidateAll");
                ctx.Step("save twice: revision 1 then 2, the first kept in history");
                var r1 = e.Save("selftest", out var e1);
                ctx.Assert.Equal(1, r1, "first save revision (" + e1 + ")", "SpecStore.Save");
                ctx.Assert.True(!e.Dirty && e.Get("events[game_over].params[qa_extra].rule") == "range:1..", "reloaded from the saved file", "SpecEdit.Save");
                e.Set("events[game_over].description", "edited twice");
                var r2 = e.Save("selftest", out var e2);
                ctx.Assert.Equal(2, r2, "second save revision (" + e2 + ")", "SpecStore.Save");
                ctx.Assert.True(File.Exists(Path.Combine(SpecStore.DeviceFolder, "history", EditScratch.Name + ".r1.json")), "r1 in history", "SpecStore.Save");
            }
            finally { EditScratch.Cleanup(); }
            yield break;
        }
    }

    [QATest("SELF-SPEC-003", "Control: a bad rule, a bad name and a bad type are refused, so they can't be saved", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class SpecEditRefusesBadValues : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            EditScratch.Cleanup();
            try
            {
                var e = EditScratch.New(); e.Reload();
                ctx.Step("type three bad values and an empty condition, then try to save");
                var bad = new[]
                {
                    e.Set("events[game_over].params[context].rule", "range:low..high"),
                    e.Set("events[game_over].params[context].name", "1context"),
                    e.Set("events[game_over].params[context].type", "integer"),
                };
                e.Add("events[game_over].params[context].conditions");
                var rev = e.Save("selftest", out var why);
                QALog.Info("test", "SELF-SPEC-003 refusals: " + string.Join(" | ", bad) + " | save: " + why);
                ctx.Assert.True(bad.All(x => x == null) && rev > 0, "planted: the bad values were accepted and saved (" + string.Join(" | ", bad) + " | " + why + ")", "planted bad values");
            }
            finally { EditScratch.Cleanup(); }
            yield break;
        }
    }

    [QATest("SELF-VAL-007", "A rule changed mid-session judges the next event by the new rule", NeedsEnvironment = false)]
    public sealed class ValRuleChangedMidSession : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var id = Guid.NewGuid().ToString();
            var e = new ValidationEngine(ValPlan.Plan, null, null);
            ctx.Step("a win game_over passes the plan as it is");
            var a = e.Judge(ValPlan.Win(id, 30), 31, "popup.win", false);
            ctx.Assert.Equal("PASS", a.verdict, "before the change: " + string.Join("; ", a.checks.Where(k => k.verdict != "PASS")), "self plan");
            ctx.Step("the owner saves context =0; the same event is judged again");
            var changed = ValPlan.Plan;
            changed.Event("game_over").@params.First(p => p.name == "context").rule = "=0";
            e.UsePlan(changed);
            var b = e.Judge(ValPlan.Win(id, 30), 40, "popup.win", false);
            var ctxCheck = b.checks.FirstOrDefault(k => k.param == "context");
            ctx.Assert.True(b.verdict == "FAIL" && ctxCheck != null && ctxCheck.rule == "=0" && ctxCheck.verdict == "FAIL",
                $"after the change: {b.verdict}, context check {ctxCheck?.rule} → {ctxCheck?.verdict}", "WP-V3 done-when");
            ctx.Assert.True(e.Rows[0].verdict == "PASS", "the earlier row keeps its verdict", "RULES R15.10");
            yield break;
        }
    }
}
