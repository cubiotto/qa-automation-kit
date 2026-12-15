using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace QA.Automation.SelfSuite
{
    // WP-V1 self-tests (RULES R8.2): the rule evaluator, the event validator and the spec store. They use their own
    // inline data, never the game's specs, so they run in the Editor too.

    sealed class FakeRuleContext : IRuleContext
    {
        public string State(string field) => field == "level" ? "5" : null;
        public CapturedEvent EventRef(string name, string step, int beforeSeq)
        {
            if (name != "game_start") return null;
            var e = new CapturedEvent { Seq = 1, Name = "game_start", Agent = "firebase-path" };
            e.Params["ID"] = "abc"; e.Params["level_id"] = "5";
            return e;
        }
        public double? Elapsed(string a, string b) => a == "1" && b == "2" ? 10.0 : (double?)null;
    }

    [QATest("SELF-RULE-001", "Every rule kind passes a good value and fails a bad one", NeedsEnvironment = false)]
    public sealed class RuleVocabulary : QATestCase
    {
        static readonly (string rule, bool present, object value, RuleVerdict want)[] Cases =
        {
            ("any", true, "x", RuleVerdict.Pass), ("any", false, null, RuleVerdict.Fail),
            ("ignore", false, null, RuleVerdict.Pass), ("ignore", true, 3L, RuleVerdict.Pass),
            ("absent", false, null, RuleVerdict.Pass), ("absent", true, "x", RuleVerdict.Fail),
            ("uuid", true, "3a8b3b68-d134-462c-af67-315b105ef681", RuleVerdict.Pass), ("uuid", true, "nope", RuleVerdict.Fail),
            ("json", true, "{\"a\":1}", RuleVerdict.Pass), ("json", true, "{", RuleVerdict.Fail),
            ("=1", true, 1L, RuleVerdict.Pass), ("=1", true, 2L, RuleVerdict.Fail), ("=1", false, null, RuleVerdict.Fail),
            ("=-1", true, -1L, RuleVerdict.Pass), ("=9.99", true, 9.99, RuleVerdict.Pass),
            ("=classic", true, "classic", RuleVerdict.Pass), ("=classic", true, "Classic", RuleVerdict.Fail),
            ("!=0", true, 1L, RuleVerdict.Pass), ("!=0", true, 0L, RuleVerdict.Fail),
            ("in:0|1", true, 1L, RuleVerdict.Pass), ("in:0|1", true, 2L, RuleVerdict.Fail),
            ("range:0..", true, 5L, RuleVerdict.Pass), ("range:0..", true, -1L, RuleVerdict.Fail),
            ("range:1..10", true, 10L, RuleVerdict.Pass), ("range:1..10", true, 11L, RuleVerdict.Fail), ("range:..5", true, 3L, RuleVerdict.Pass),
            ("regex:^[0-9]+$", true, "123", RuleVerdict.Pass), ("regex:^[0-9]+$", true, "12a", RuleVerdict.Fail),
            ("=state.level", true, "5", RuleVerdict.Pass), ("=state.level", true, "4", RuleVerdict.Fail), ("=state.unknown", true, "4", RuleVerdict.Skip),
            ("=event(game_start@1).ID", true, "abc", RuleVerdict.Pass), ("=event(game_start@1).ID", true, "zzz", RuleVerdict.Fail),
            ("!=event(game_start@1).ID", true, "zzz", RuleVerdict.Pass), ("=event(tutorial).step", true, 0L, RuleVerdict.Fail),
            ("=elapsed(1,2)~2", true, 11L, RuleVerdict.Pass), ("=elapsed(1,2)~2", true, 13L, RuleVerdict.Fail), ("=elapsed(3,4)~2", true, 1L, RuleVerdict.Skip),
            ("range:a..b", true, 1L, RuleVerdict.Fail), ("bogus", true, 1L, RuleVerdict.Fail),
        };

        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step($"evaluate {Cases.Length} rule cases");
            var fake = new FakeRuleContext();
            var wrong = new List<string>();
            foreach (var c in Cases)
            {
                var r = RuleEvaluator.Evaluate(c.rule, c.present, c.value, fake);
                if (r.Verdict != c.want) wrong.Add($"'{c.rule}' on {(c.present ? RuleEvaluator.Format(c.value) : "(absent)")}: {r.Verdict} (want {c.want}) {r.Detail}");
            }
            ctx.Step("check rule syntax (the editor's guard)");
            if (RuleEvaluator.Check("in:0|1") != null) wrong.Add("Check(in:0|1) should be valid");
            if (RuleEvaluator.Check("regex:(") == null) wrong.Add("Check(regex:() should be refused");
            if (RuleEvaluator.Check("bogus") == null) wrong.Add("Check(bogus) should be refused");
            if (RuleEvaluator.Check("=elapsed(1,2)~2") != null) wrong.Add("Check(=elapsed(1,2)~2) should be valid");
            ctx.Assert.True(wrong.Count == 0, $"{Cases.Length} rule cases + 4 syntax checks as expected{(wrong.Count > 0 ? ": " + string.Join(" | ", wrong) : "")}", "SIGNATURE_INDEX §5.1");
            yield break;
        }
    }

    static class SelfPlan
    {
        // A small plan in the real format: game_over with the owner's context rule (D-029)
        public const string Json = @"{ ""schema"": ""qa-spec/1.0"", ""spec"": ""tracking_plan"", ""events"": [ { ""name"": ""game_over"", ""params"": [
            { ""name"": ""ID"", ""required"": true, ""type"": ""string"", ""rule"": ""uuid"" },
            { ""name"": ""level_id"", ""required"": true, ""type"": ""string"", ""rule"": ""regex:^[0-9]+$"" },
            { ""name"": ""level_abandoned"", ""required"": true, ""type"": ""long"", ""rule"": ""in:0|1"" },
            { ""name"": ""context"", ""required"": true, ""type"": ""long"", ""rule"": ""in:-1|0|1"", ""source"": ""self plan"",
              ""conditions"": [ { ""when"": { ""param"": ""level_abandoned"", ""equals"": ""1"" }, ""then"": ""=-1"" } ] },
            { ""name"": ""lose_cause"", ""required"": false, ""type"": ""string"", ""rule"": ""=out of lives"",
              ""conditions"": [ { ""when"": { ""param"": ""context"", ""equals"": ""1"" }, ""then"": ""absent"" } ] } ] } ] }";

        public static TrackingPlanSpec Plan => JsonConvert.DeserializeObject<TrackingPlanSpec>(Json);

        public static CapturedEvent GameOver(params (string k, object v)[] ps)
        {
            var e = new CapturedEvent { Seq = 9001, Name = "game_over", Agent = "firebase-path" };
            foreach (var (k, v) in ps) e.Params[k] = v;
            return e;
        }
    }

    [QATest("SELF-EVENT-003", "A valid event passes; extra params and unknown events are UNEXPECTED", NeedsEnvironment = false)]
    public sealed class EventJudgedPass : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            var plan = SelfPlan.Plan; var fake = new FakeRuleContext();
            ctx.Step("judge a win game_over that follows the plan");
            var win = EventValidator.Validate(SelfPlan.GameOver(("ID", Guid.NewGuid().ToString()), ("level_id", "1"), ("level_abandoned", 0L), ("context", 1L)), plan, fake);
            ctx.Assert.Equal("PASS", win.Verdict, "verdict of a valid win game_over: " + win, "self plan");
            ctx.Step("judge the same with an extra param, and an event not in the plan");
            var extra = EventValidator.Validate(SelfPlan.GameOver(("ID", Guid.NewGuid().ToString()), ("level_id", "1"), ("level_abandoned", 0L), ("context", 1L), ("surprise", "x")), plan, fake);
            ctx.Assert.Equal("UNEXPECTED", extra.Verdict, "verdict with a param not in the plan: " + extra, "RULES R15.6");
            var unknown = EventValidator.Validate(new CapturedEvent { Seq = 9002, Name = "level_up", Agent = "firebase-path" }, plan, fake);
            ctx.Assert.Equal("UNEXPECTED", unknown.Verdict, "verdict of an event not in the plan", "RULES R15.6");
            ctx.Step("ignore what isn't a judged game event");
            ctx.Assert.True(!EventValidator.IsJudged(new CapturedEvent { Name = "game_over", Agent = "ua" }) && !EventValidator.IsJudged(new CapturedEvent { Name = "(show_banner)", Agent = "firebase-path" })
                && !EventValidator.IsJudged(new CapturedEvent { Name = "qa_probe_selftest", Agent = "firebase-path" }), "ua copies, (calls) and qa_* are not judged", "EventValidator.IsJudged");
            yield break;
        }
    }

    [QATest("SELF-EVENT-004", "A planted game_over without context on abandon is judged FAIL (as F-026)", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class EventJudgedFail : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("judge an abandon game_over that leaves context out");
            var v = EventValidator.Validate(SelfPlan.GameOver(("ID", Guid.NewGuid().ToString()), ("level_id", "1"), ("level_abandoned", 1L)), SelfPlan.Plan, new FakeRuleContext());
            QALog.Info("test", "SELF-EVENT-004 verdict: " + v);
            ctx.Assert.Equal("PASS", v.Verdict, "game_over verdict (" + string.Join("; ", v.Failed.Select(c => c.ToString())) + ")", "planted: context must be -1 when level_abandoned = 1");
            yield break;
        }
    }

    [QATest("SELF-SPEC-001", "A spec saved on the device gets revision, history, and resets to the baked one", NeedsEnvironment = false)]
    public sealed class SpecStoreRoundTrip : QATestCase
    {
        const string Name = "qa_selftest_spec";

        public override IEnumerator Run(QAContext ctx)
        {
            Cleanup();
            ctx.Step("save a scratch spec twice");
            var r1 = SpecStore.Save(Name, JObject.Parse("{\"schema\":\"qa-spec/1.0\",\"spec\":\"qa_selftest\",\"value\":1}"), "selftest");
            var r2 = SpecStore.Save(Name, JObject.Parse(SpecStore.Text(Name)), "selftest");
            ctx.Assert.Equal(1, r1, "first revision", "SpecStore.Save");
            ctx.Assert.Equal(2, r2, "second revision", "SpecStore.Save");
            ctx.Assert.Equal("device r2", SpecStore.Origin(Name), "origin after two saves", "SpecStore.Origin");
            ctx.Assert.True(File.Exists(Path.Combine(SpecStore.DeviceFolder, "history", Name + ".r1.json")), "r1 kept in history", "RULES R15.4");
            ctx.Step("reset to baked (there is none, so missing)");
            SpecStore.ResetToBaked(Name);
            ctx.Assert.Equal("missing", SpecStore.Origin(Name), "origin after reset", "SpecStore.ResetToBaked");
            yield break;
        }

        public override IEnumerator Teardown(QAContext ctx) { Cleanup(); yield break; }

        static void Cleanup()
        {
            try
            {
                var main = Path.Combine(SpecStore.DeviceFolder, Name + ".json");
                if (File.Exists(main)) File.Delete(main);
                var hist = Path.Combine(SpecStore.DeviceFolder, "history");
                if (Directory.Exists(hist)) foreach (var f in Directory.GetFiles(hist, Name + ".r*.json")) File.Delete(f);
                SpecStore.Invalidate(Name);
            }
            catch (Exception e) { QALog.Warn("test", "SELF-SPEC-001 cleanup: " + e.Message); }
        }
    }

    // WP-SYNC (D-058): a device copy knows which master it was made from. A scratch spec with a planted baked copy
    // (SpecStore.BakedText) stands for "this build's specs" (r3, contentSha aaaa).
    static class BaseScratch
    {
        public const string Name = "qa_selftest_base";
        public const string Baked = "{\"schema\":\"qa-spec/1.0\",\"spec\":\"qa_selftest_base\",\"revision\":3,\"contentSha\":\"aaaa\",\"value\":1}";
        static Func<string, string> s_saved;

        public static void Plant() { Cleanup(); s_saved = SpecStore.BakedText; SpecStore.BakedText = n => n == Name ? Baked : s_saved(n); SpecStore.Invalidate(Name); }
        public static void Restore() { if (s_saved != null) SpecStore.BakedText = s_saved; s_saved = null; Cleanup(); }
        public static string DevicePath => Path.Combine(SpecStore.DeviceFolder, Name + ".json");
        public static string[] History() { var h = Path.Combine(SpecStore.DeviceFolder, "history"); return Directory.Exists(h) ? Directory.GetFiles(h, Name + ".r*.json") : new string[0]; }
        public static void WriteDevice(string json) { Directory.CreateDirectory(SpecStore.DeviceFolder); File.WriteAllText(DevicePath, json); SpecStore.Invalidate(Name); }
        /// As Push-Specs.ps1 does while the game runs: the file changes and the store is not told (a later write time).
        public static void Push(string json)
        {
            var before = File.Exists(DevicePath) ? File.GetLastWriteTimeUtc(DevicePath) : DateTime.UtcNow;
            File.WriteAllText(DevicePath, json); File.SetLastWriteTimeUtc(DevicePath, before.AddSeconds(5));
        }
        public static string Copy(int r) => "{\"spec\":\"qa_selftest_base\",\"revision\":" + r + ",\"contentSha\":\"c" + r + "\",\"baseSha\":\"c" + r + "\",\"baseRevision\":" + r + ",\"value\":" + r + "}";
        public static int Value() => (int?)SpecStore.Json(Name)?["value"] ?? -1;

        public static void Cleanup()
        {
            try
            {
                if (File.Exists(DevicePath)) File.Delete(DevicePath);
                foreach (var f in History()) File.Delete(f);
                SpecStore.Invalidate(Name);
            }
            catch (Exception e) { QALog.Warn("test", "base scratch cleanup: " + e.Message); }
        }
    }

    [QATest("SELF-SPEC-004", "A device copy keeps the master it was made from; an old unedited copy gives way to the build's specs", NeedsEnvironment = false)]
    public sealed class SpecBaseTracking : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            BaseScratch.Plant();
            ctx.Step("edit on top of the build's specs: baseSha / baseRevision come from the baked copy, contentSha goes");
            ctx.Assert.Equal("baked r3", SpecStore.Origin(BaseScratch.Name), "origin before any edit", "SpecStore.Origin");
            var doc = SpecStore.Json(BaseScratch.Name); doc["value"] = 2;
            ctx.Assert.Equal(4, SpecStore.Save(BaseScratch.Name, doc, "selftest"), "revision after the first save", "SpecStore.Save");
            var saved = JObject.Parse(File.ReadAllText(BaseScratch.DevicePath));
            ctx.Assert.Equal("aaaa", (string)saved["baseSha"], "baseSha", "SIGNATURE_INDEX 5.2");
            ctx.Assert.Equal(3, (int?)saved["baseRevision"] ?? -1, "baseRevision", "SIGNATURE_INDEX 5.2");
            ctx.Assert.True(saved["contentSha"] == null, "contentSha removed after an edit", "SIGNATURE_INDEX 5.2");
            ctx.Assert.Equal(SpecBase.Edited, SpecStore.BaseState(BaseScratch.Name), "state after the edit", "SpecStore.BaseState");
            ctx.Assert.Equal(5, SpecStore.Save(BaseScratch.Name, SpecStore.Json(BaseScratch.Name), "selftest"), "revision after a second save", "SpecStore.Save");
            ctx.Assert.Equal("aaaa", (string)JObject.Parse(File.ReadAllText(BaseScratch.DevicePath))["baseSha"], "baseSha kept across saves", "SIGNATURE_INDEX 5.2");

            ctx.Step("history is never overwritten: reset, then save r4 again");
            SpecStore.ResetToBaked(BaseScratch.Name);
            var d2 = SpecStore.Json(BaseScratch.Name); d2["value"] = 7;
            SpecStore.Save(BaseScratch.Name, d2, "selftest");                        // r4 again (from baked r3)
            SpecStore.Save(BaseScratch.Name, SpecStore.Json(BaseScratch.Name), "selftest"); // r5: the second r4 goes to history
            var r4 = BaseScratch.History().Count(f => Path.GetFileName(f).StartsWith(BaseScratch.Name + ".r4."));
            ctx.Assert.Equal(2, r4, "history files for r4 (both kept)", "WP-SYNC G5");

            ctx.Step("an unedited copy of older specs (r2) is retired and the build's r3 applies");
            var before = BaseScratch.History().Length;
            BaseScratch.WriteDevice("{\"spec\":\"qa_selftest_base\",\"revision\":2,\"contentSha\":\"bbbb\",\"baseSha\":\"bbbb\",\"baseRevision\":2,\"value\":0}");
            ctx.Assert.Equal("baked r3", SpecStore.Origin(BaseScratch.Name), "origin with a stale unedited copy", "WP-SYNC G4");
            ctx.Assert.True(!File.Exists(BaseScratch.DevicePath) && BaseScratch.History().Length == before + 1, "the stale copy moved to history", "WP-SYNC G4");

            ctx.Step("an edited copy of older specs is kept and flagged");
            BaseScratch.WriteDevice("{\"spec\":\"qa_selftest_base\",\"revision\":3,\"baseSha\":\"bbbb\",\"baseRevision\":2,\"value\":9}");
            ctx.Assert.Equal(SpecBase.StaleEdited, SpecStore.BaseState(BaseScratch.Name), "state of an edited stale copy", "WP-SYNC G4");
            ctx.Assert.True(SpecStore.Origin(BaseScratch.Name).Contains("older specs"), "origin says so: " + SpecStore.Origin(BaseScratch.Name), "WP-SYNC G4");
            ctx.Assert.Equal(9, (int?)SpecStore.Json(BaseScratch.Name)["value"] ?? -1, "the edited copy is still the one used", "D-058: never drop an edit");

            ctx.Step("a copy pushed from a newer master than the build is kept");
            BaseScratch.WriteDevice("{\"spec\":\"qa_selftest_base\",\"revision\":5,\"contentSha\":\"cccc\",\"baseSha\":\"cccc\",\"baseRevision\":5,\"value\":5}");
            ctx.Assert.Equal(SpecBase.Newer, SpecStore.BaseState(BaseScratch.Name), "state of a newer pushed copy", "SIGNATURE_INDEX 5.2");
            ctx.Assert.Equal("device r5", SpecStore.Origin(BaseScratch.Name), "origin of a newer pushed copy", "SIGNATURE_INDEX 5.2");
            yield break;
        }

        public override IEnumerator Teardown(QAContext ctx) { BaseScratch.Restore(); yield break; }
    }

    [QATest("SELF-SPEC-904", "Control: an edited copy of older specs judged 'up to date' turns red", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class SpecBaseStaleControl : QATestCase
    {
        public override IEnumerator Run(QAContext ctx)
        {
            BaseScratch.Plant();
            BaseScratch.WriteDevice("{\"spec\":\"qa_selftest_base\",\"revision\":3,\"baseSha\":\"bbbb\",\"baseRevision\":2,\"value\":9}");
            ctx.Step("planted: a device copy edited on r2 while the build has r3");
            ctx.Assert.Equal(SpecBase.Current, SpecStore.BaseState(BaseScratch.Name), "device copy state", "planted: it is StaleEdited, so this must fail");
            yield break;
        }

        public override IEnumerator Teardown(QAContext ctx) { BaseScratch.Restore(); yield break; }
    }

    // WP-UX step 7 (SIGNATURE_INDEX section 6.1): Sync on the PC pushes a copy while the game runs.
    [QATest("SELF-SPEC-005", "A copy sent by Sync on the PC applies at once; an edit started on the old copy is not saved over it", NeedsEnvironment = false)]
    public sealed class SpecPushedCopy : QATestCase
    {
        double m_poll;
        public override IEnumerator Run(QAContext ctx)
        {
            BaseScratch.Plant(); m_poll = SpecStore.PollSeconds; SpecStore.PollSeconds = 0;
            ctx.Step("the phone reads its copy (r5), then Sync on the PC replaces the file (r6) without a restart");
            BaseScratch.WriteDevice(BaseScratch.Copy(5));
            ctx.Assert.Equal(5, BaseScratch.Value(), "value before the push", "SpecStore.Text");
            int told = 0; Action<string, int> h = (n, r) => { if (n == BaseScratch.Name) told++; };
            SpecStore.Saved += h;
            BaseScratch.Push(BaseScratch.Copy(6));
            ctx.Assert.Equal(6, BaseScratch.Value(), "value after the push", "WP-UX step 7");
            SpecStore.Saved -= h;
            ctx.Assert.Equal(1, told, "a running session is told once", "SpecStore.Saved");

            ctx.Step("an edit started on the old copy is refused and nothing is written; after Undo it may be saved");
            var text = "old"; int saves = 0;
            var e = new SpecEdit("unlock_flow") { Loader = n => new JObject { ["schema"] = "qa-spec/1.0", ["spec"] = "unlock_flow" }, Current = n => text, Saver = (n, d, b) => { saves++; return 1; } };
            e.Reload();
            text = "new";
            var rev = e.Save("selftest", out var err);
            ctx.Assert.True(rev == -1 && saves == 0 && err != null && err.Contains("came from the PC"), "save refused: " + err, "WP-UX step 7");
            e.Reload();
            ctx.Assert.True(!e.NewCopyArrived, "after Undo the working copy is the new one", "SpecEdit.Reload");
            yield break;
        }

        public override IEnumerator Teardown(QAContext ctx) { SpecStore.PollSeconds = m_poll; BaseScratch.Restore(); yield break; }
    }

    [QATest("SELF-SPEC-905", "Control: with the check for new copies switched off, a pushed copy is missed and this turns red", NeedsEnvironment = false, ExpectedResult = "FAIL")]
    public sealed class SpecPushedCopyControl : QATestCase
    {
        double m_poll;
        public override IEnumerator Run(QAContext ctx)
        {
            BaseScratch.Plant(); m_poll = SpecStore.PollSeconds; SpecStore.PollSeconds = 1e9;
            BaseScratch.WriteDevice(BaseScratch.Copy(5));
            ctx.Step("planted: the store never looks for a new copy, then Sync pushes r6");
            BaseScratch.Value();
            BaseScratch.Push(BaseScratch.Copy(6));
            ctx.Assert.Equal(6, BaseScratch.Value(), "value after the push", "planted: the old copy stays, so this must fail");
            yield break;
        }

        public override IEnumerator Teardown(QAContext ctx) { SpecStore.PollSeconds = m_poll; BaseScratch.Restore(); yield break; }
    }
}
