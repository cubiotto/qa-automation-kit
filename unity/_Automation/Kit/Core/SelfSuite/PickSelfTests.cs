using System.Collections;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace QA.Automation.SelfSuite
{
    // WP-PICK self-tests (SIGNATURE_INDEX section 11, RULES R8.2): events picked from the game code. A catalog event not
    // picked is quiet (NOT TESTED), an unticked event too, an event outside the catalog is still Extra, and a value
    // pre-filled from the code is counted until a QA checks it.

    static class PickCases
    {
        // the shape Code Scanner writes (qa-event-catalog/1.0), cut down: one sent event, one unused, one Adjust-only, one pattern
        public const string CatalogJson = @"{ ""schema"": ""qa-event-catalog/1.0"", ""game"": ""self"", ""gameCommit"": ""32176a6"", ""events"": [
          { ""name"": ""game_start"", ""status"": ""sent"", ""destination"": ""firebase"", ""params"": [],
            ""prefill"": { ""name"": ""game_start"", ""params"": [] } },
          { ""name"": ""tutorial"", ""status"": ""sent"", ""destination"": ""firebase"",
            ""params"": [ { ""name"": ""step"", ""type"": ""long"", ""sent"": ""always"", ""values"": [ ""0"", ""1"" ] } ],
            ""prefill"": { ""name"": ""tutorial"", ""description"": """", ""row"": ""code"",
              ""params"": [ { ""name"": ""step"", ""required"": true, ""type"": ""long"", ""rule"": ""in:0|1"", ""ruleOrigin"": ""code"", ""conditions"": [], ""source"": ""code@32176a6 TutorialManager.cs:107"", ""checkByHand"": true, ""row"": ""code"" } ] } },
          { ""name"": ""bi_rate"", ""status"": ""unused"", ""destination"": ""firebase"",
            ""params"": [ { ""name"": ""official"", ""type"": ""long"", ""sent"": ""always"", ""values"": [ ""1"" ] } ],
            ""prefill"": { ""name"": ""bi_rate"", ""params"": [ { ""name"": ""official"", ""required"": true, ""type"": ""long"", ""rule"": ""=1"", ""source"": ""code@32176a6 RatingManager.cs:54"", ""checkByHand"": true } ] } },
          { ""name"": ""finish_tutorial"", ""status"": ""no-caller"", ""destination"": ""adjust"", ""params"": [],
            ""prefill"": { ""name"": ""finish_tutorial"", ""source"": ""code@32176a6 AnalyticsManager.cs:311"", ""checkByHand"": true, ""params"": [] } },
          { ""name"": ""retained_user_day_{N}"", ""pattern"": true, ""status"": ""sent"", ""destination"": ""adjust"", ""params"": [],
            ""prefill"": { ""name"": ""retained_user_day_{N}"", ""source"": ""code@32176a6 AnalyticsManager.cs:649"", ""checkByHand"": true, ""params"": [] } } ] }";

        public static EventCatalog Catalog => JsonConvert.DeserializeObject<EventCatalog>(CatalogJson);

        /// ValPlan's plan (game_start, game_over) with tutorial picked from the catalog and game_start unticked.
        public static TrackingPlanSpec Plan(bool untickStart)
        {
            var doc = JObject.Parse(ValPlan.Json);
            var tut = (JObject)Catalog.Find("tutorial").prefill.DeepClone();
            ((JArray)doc["events"]).Add(tut);
            if (untickStart) ((JArray)doc["events"]).OfType<JObject>().First(e => (string)e["name"] == "game_start")["notTested"] = true;
            return doc.ToObject<TrackingPlanSpec>();
        }

        public static CapturedEvent Ev(string name, string agent, params (string k, object v)[] ps)
        {
            var e = ValPlan.Ev(name, ps); e.Agent = agent; return e;
        }
    }

    [QATest("SELF-PICK-001", "Live Check: unpicked catalog events are quiet, events outside the catalog are Extra, picked ones are judged", NeedsEnvironment = false)]
    public sealed class PickLiveCheck : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var cat = PickCases.Catalog;
            var e = new ValidationEngine(PickCases.Plan(untickStart: true), null, null, cat);

            ctx.Step("bi_rate: in the game code, not picked → Not tested, not Extra, not in the list");
            var r = e.Judge(PickCases.Ev("bi_rate", "firebase-path", ("official", 1L)), 1, "screen.home", false);
            ctx.Assert.Equal(EventValidator.NotTested, r.verdict, "bi_rate verdict", "D-063: an unpicked catalog event is quiet");
            ctx.Assert.True(e.Rows.Count == 0 && e.Counts().unexpected == 0 && e.Counts().notTested == 1, $"rows {e.Rows.Count}, extra {e.Counts().unexpected}, not tested {e.Counts().notTested}", "SIGNATURE_INDEX 11: kept out of the list, counted quietly");

            ctx.Step("game_start: unticked (notTested) → Not tested, its rows kept");
            r = e.Judge(ValPlan.Start("g1"), 2, "screen.gameplay", false);
            ctx.Assert.Equal(EventValidator.NotTested, r.verdict, "unticked game_start", "D-064: unticked = quiet");
            ctx.Assert.True(e.Plan.Event("game_start").@params.Count > 0, "game_start keeps its parameters", "D-064: nothing deleted");

            ctx.Step("qa_outside: not in the catalog → Extra, as before");
            r = e.Judge(PickCases.Ev("qa_outside", "firebase-path"), 3, "screen.home", false);
            ctx.Assert.Equal("UNEXPECTED", r.verdict, "event outside the catalog", "D-063: still Extra");
            ctx.Assert.Equal(1, e.Counts().unexpected, "Extra count", "D-063");

            ctx.Step("tutorial: picked from the catalog → judged by its prefill (in:0|1)");
            r = e.Judge(PickCases.Ev("tutorial", "firebase-path", ("step", 1L)), 4, "screen.gameplay", false);
            ctx.Assert.Equal("PASS", r.verdict, "tutorial step 1", "prefill rule in:0|1");
            r = e.Judge(PickCases.Ev("tutorial", "firebase-path", ("step", 7L)), 5, "screen.gameplay", false);
            ctx.Assert.Equal("FAIL", r.verdict, "tutorial step 7", "a picked event is judged, a wrong value fails");

            ctx.Step("patterns and Adjust-only events");
            ctx.Assert.True(EventNames.Matches("retained_user_day_{N}", "retained_user_day_7") && !EventNames.Matches("retained_user_day_{N}", "retained_user_day_") && !EventNames.Matches("retained_user_day_{N}", "xretained_user_day_7"),
                            "retained_user_day_{N} matches retained_user_day_7 only", "EventNames.Matches");
            ctx.Assert.Equal("retained_user_day_{N}", EventNames.FromFormat("retained_user_day_{0}"), "pattern from a format", "EventNames.FromFormat");
            ctx.Assert.True(cat.Find("retained_user_day_14")?.name == "retained_user_day_{N}", "a runtime name finds its pattern", "EventCatalog.Find");
            var ua = PickCases.Ev("finish_tutorial", "ua");
            ctx.Assert.True(EventValidator.IsJudged(ua, cat) && !EventValidator.IsJudged(ua, null), "the UA copy of an Adjust-only catalog event is judged (only with the catalog)", "IsJudged(e, catalog)");
            ctx.Assert.True(!EventValidator.IsJudged(PickCases.Ev("game_over", "ua"), cat), "the UA copy of a Firebase event is still not judged", "IsJudged: no double count");

            ctx.Step("the count of values from the code still to check");
            ctx.Assert.Equal("tutorial.step", string.Join(",", e.Plan.ToCheck()), "values to check", "TrackingPlanSpec.ToCheck");
            e.Finish(6);
            ctx.Assert.True(!e.NotSeen.Any(n => n.what.Contains("game_start")), "an unticked event is not listed as Not checked this time", "free play NOT SEEN skips not-tested events");
            var report = new ValidationReport(new ValSessionData { runId = "self" }, e).Module(new RunRecord());
            ctx.Assert.True((int)report["toCheck"]["count"] == 1 && ((JArray)report["notTested"]).Count == 2, $"report: toCheck {report["toCheck"]["count"]}, notTested {((JArray)report["notTested"]).Count}", "ValidationReport module");
            yield break;
        }
    }

    [QATest("SELF-PICK-002", "Expected results editor: pick from the game code, Tested Yes/No, Looks right", NeedsEnvironment = false)]
    public sealed class PickEditor : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var cat = PickCases.Catalog;
            var edit = new SpecEdit("tracking_plan", JObject.Parse(ValPlan.Json)) { Current = null };

            ctx.Step("add tutorial from the catalog: its value arrives marked check by hand");
            var path = edit.AddFromCatalog(cat.Find("tutorial"));
            ctx.Assert.Equal("events[tutorial]", path, "path", "SpecEdit.AddFromCatalog");
            ctx.Assert.Equal("in:0|1", edit.Get(path + ".params[step].rule"), "pre-filled rule", "the catalog's prefill");
            ctx.Assert.Equal(1, edit.ToCheckCount(), "values to check", "SpecEdit.ToCheckCount");
            ctx.Assert.True(edit.ValidateAll().Count == 0, "the picked event can be saved: " + string.Join(" | ", edit.ValidateAll()), "SpecEdit.ValidateAll");

            ctx.Step("finish_tutorial (no params) and a pattern event: the event itself is marked");
            edit.AddFromCatalog(cat.Find("finish_tutorial"));
            edit.AddFromCatalog(cat.Find("retained_user_day_{N}"));
            ctx.Assert.Equal(3, edit.ToCheckCount(), "values to check", "an event without params counts once");
            ctx.Assert.True(edit.ValidateAll().Count == 0, "a pattern name is a valid event name: " + string.Join(" | ", edit.ValidateAll()), "SpecFieldKind.EventName");

            ctx.Step("Tested No keeps the rows; Yes brings them back as they were");
            edit.SetTested("tutorial", false);
            ctx.Assert.True(edit.Get("events[tutorial].params[step].rule") == "in:0|1" && edit.ToCheckCount() == 2, "unticked: rows kept, not counted", "D-064");
            edit.AddFromCatalog(cat.Find("tutorial"));
            ctx.Assert.True(SpecEdit.NotTested((JObject)((JArray)edit.Doc["events"]).First(x => (string)x["name"] == "tutorial")) == false && edit.ToCheckCount() == 3, "picked again: tested, as it was", "D-064");

            ctx.Step("Looks right and an edit remove the mark");
            edit.Confirm("events[finish_tutorial]");
            ctx.Assert.Equal(2, edit.ToCheckCount(), "after Looks right", "SpecEdit.Confirm");
            ctx.Assert.True(edit.Set("events[tutorial].params[step].rule", "in:0|1|2") == null && edit.ToCheckCount() == 1, "an edit is a check by hand", "SpecEdit.Set");
            ctx.Assert.True(((string)edit.Doc["events"].First(x => (string)x["name"] == "tutorial")["params"][0]["source"]).StartsWith("owner "), "the edited value's source is the owner", "RULES R15.3");
            yield break;
        }
    }

    [QATest("SELF-PICK-901", "Control: without the catalog, an unpicked game-code event is Extra (asserted quiet)", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class PickCatalogControl : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("planted: the engine has no catalog, so bi_rate can't be known as an event of the game code");
            var e = new ValidationEngine(PickCases.Plan(untickStart: false), null, null, null);
            var r = e.Judge(PickCases.Ev("bi_rate", "firebase-path", ("official", 1L)), 1, "screen.home", false);
            ctx.Assert.Equal(EventValidator.NotTested, r.verdict, "bi_rate verdict", "planted: without the catalog it is Extra, so this must fail");
            yield break;
        }
    }

    [QATest("SELF-PICK-902", "Control: a planted unchecked value is counted (asserted not counted)", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class PickCountControl : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("planted: game_over.ID marked from the code, check by hand");
            var plan = ValPlan.Plan;
            plan.Event("game_over").@params.First(p => p.name == "ID").checkByHand = true;
            ctx.Assert.Equal(0, plan.ToCheck().Count, "values to check", "planted: one value is unchecked, so this must fail");
            yield break;
        }
    }
}
