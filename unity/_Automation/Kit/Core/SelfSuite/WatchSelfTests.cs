using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace QA.Automation.SelfSuite
{
    // WP-AUTO step 4b-d self-tests (SIGNATURE_INDEX section 21): what a Live Check watches, on inline data only.

    [QATest("SELF-VAL-011", "What to watch: topics from the plan (two topics, Other events, the built-ins); unwatched events not judged; free play's never-sent list only watched", NeedsEnvironment = false)]
    public sealed class WatchTopics : QATestCase
    {
        static TrackingPlanSpec Plan() => new TrackingPlanSpec { events = new List<EventSpec> {
            new EventSpec { name = "game_start", topic = "Starting and ending levels" },
            new EventSpec { name = "game_over", topic = "Starting and ending levels; Hearts and losing" },
            new EventSpec { name = "bi_resource_event", topic = "Boosters; Hearts and losing" },
            new EventSpec { name = "tutorial" },                                           // no topic: Other events
            new EventSpec { name = "ad_impression", topic = "Ads", notTested = true } } };   // not tested: in no topic

        public override IEnumerator Run(QAContext ctx)
        {
            var plan = Plan();
            ctx.Step("topics in the order they first appear, then Other events, Feature unlocks, Saved progress");
            var topics = QAWatch.Topics(plan, true, true);
            ctx.Assert.Equal("Starting and ending levels, Hearts and losing, Boosters, Other events, Feature unlocks, Saved progress", string.Join(", ", topics.Select(t => t.id)), "the topics", "QAWatch.Topics");
            ctx.Assert.Equal("events game_over, bi_resource_event", topics.First(t => t.id == "Hearts and losing").about, "an event in two topics is in both", "QAWatch.Topics");
            ctx.Assert.True(topics.All(t => t.id != "Ads"), "an event not tested makes no topic", "D-064");
            ctx.Assert.Equal("Starting and ending levels, Hearts and losing, Boosters, Other events", string.Join(", ", QAWatch.Topics(plan, false, false).Select(t => t.id)), "no unlocks, no level picture: no built-ins", "QAWatch.Topics");

            ctx.Step("which events a watch list judges");
            var boosters = new List<string> { "Boosters" };
            ctx.Assert.True(QAWatch.WatchesEvent(boosters, plan, "bi_resource_event") && !QAWatch.WatchesEvent(boosters, plan, "game_start"), "Boosters: bi_resource_event yes, game_start no", "QAWatch.WatchesEvent");
            ctx.Assert.True(QAWatch.WatchesEvent(new List<string> { "Hearts and losing" }, plan, "game_over"), "Hearts and losing watches game_over (its second topic)", "QAWatch.WatchesEvent");
            ctx.Assert.True(QAWatch.WatchesEvent(new List<string> { "Other events" }, plan, "tutorial") && QAWatch.WatchesEvent(null, plan, "anything"), "Other events, and everything", "QAWatch.WatchesEvent");
            ctx.Assert.True(QAWatch.Watches(null, QAWatch.Unlocks) && !QAWatch.Watches(boosters, QAWatch.Unlocks), "Feature unlocks: on with everything, off with Boosters only", "QAWatch.Watches");
            ctx.Assert.Equal("Boosters, Saved progress", QAWatch.Words(new List<string> { "Boosters", "Saved progress" }), "in words", "QAWatch.Words");

            ctx.Step("free play: the never-sent list names watched events only");
            var e = new ValidationEngine(plan, null, null) { Watched = n => QAWatch.WatchesEvent(boosters, plan, n) };
            e.Finish(10);
            ctx.Assert.Equal("event bi_resource_event (free play: never sent in this session)", string.Join(" | ", e.NotSeen.Select(x => x.what)), "only the watched event is listed as never sent", "ValidationEngine.Watched");
            var all = new ValidationEngine(plan, null, null); all.Finish(10);
            ctx.Assert.Equal(4, all.NotSeen.Count, "watching everything lists every tested event", "ValidationEngine.Finish");
            yield break;
        }
    }

    [QATest("SELF-VAL-012", "Saved progress while you play: the same level, hearts and board pass; a lost heart or a new game_start fails; the planted control fails", NeedsEnvironment = false)]
    public sealed class WatchLiveResume : QATestCase
    {
        static LevelPicture Pic(int hearts, string board = "a|b|x|-", int found = 2) => new LevelPicture { level = 4, hearts = hearts, found = found, total = 5, size = 5, progress = $"{found} of 5 fossils found", board = board };

        public override IEnumerator Run(QAContext ctx)
        {
            ctx.Step("came back as it was: PASS, in words");
            var ok = QALiveResume.Judge(new ResumeRecord { how = "home", before = Pic(2), after = Pic(2) }, 1, 30, 4);
            ctx.Assert.True(ok.verdict == "PASS" && ok.says.StartsWith("came back as it was after Back to Home: level 4, 2 hearts"), "in words: " + ok.says, "QALiveResume.Judge");
            var app = QALiveResume.Judge(new ResumeRecord { how = "app", before = Pic(2), after = Pic(2) }, 2, 60, 12);
            ctx.Assert.True(app.says.Contains("after leaving the app and coming back"), "the app left: " + app.says, "ResumeRun.HowWords");

            ctx.Step("what differs fails, the first problem in words");
            var heart = QALiveResume.Judge(new ResumeRecord { how = "home", before = Pic(2), after = Pic(1) }, 3, 90, 4);
            ctx.Assert.True(heart.verdict == "FAIL" && heart.says.StartsWith("The hearts after Back to Home: expected 2 hearts, but 1 heart"), "a lost heart: " + heart.says, "the 3e rule");
            var restarted = QALiveResume.Judge(new ResumeRecord { how = "app", before = Pic(2), after = Pic(2), gameStarts = 1 }, 4, 120, 4);
            ctx.Assert.True(restarted.verdict == "FAIL" && restarted.says.Contains("no game_start"), "a new game_start: " + restarted.says, "KB section 6");

            ctx.Step("control: one heart more planted on a good return must FAIL, and is kept out of the counts");
            var planted = QALiveResume.Judge(new ResumeRecord { how = "home", before = Pic(2), after = Pic(2) }, 5, 150, 4, planted: true);
            ctx.Assert.True(planted.verdict == "FAIL" && planted.planted, "the planted heart is caught: " + planted.says, "RULES R8.2");
            var session = new ValSessionData { resume = new List<ValResumeRow> { ok, app, heart, planted } };
            ctx.Assert.Equal("2/1", $"{QALiveResume.Counts(session).pass}/{QALiveResume.Counts(session).fail}", "passed/failed, planted left out", "QALiveResume.Counts");
            yield break;
        }
    }
}
