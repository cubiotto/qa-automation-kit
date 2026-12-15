using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace QA.Automation
{
    // WP-AUTO step 4b-d (owner 2026-10-21, SIGNATURE_INDEX section 21): what a Live Check watches. The topics come from
    // the expected results (Tracking events' Topic column) plus two that are not events: Feature unlocks (the unlock
    // checkpoints) and Saved progress (a level left mid-way and come back to). A tested event with no topic is in
    // Other events. A null watch list = everything (the Live Check as before).

    public sealed class WatchTopic
    {
        public string id, name, about;
        /// The plan's events in this topic (empty for the two built-in topics).
        public List<string> events = new List<string>();
        /// Step 4b-f: the game rules in this topic (rule ids, from the Game_rules Topic column).
        public List<string> rules = new List<string>();
        public bool builtin;
    }

    public static class QAWatch
    {
        /// GameRules: the step 4b-e chip, gone in 4b-f (each topic judges its own rules); a remembered choice holding it
        /// still watches every rule.
        public const string Unlocks = "Feature unlocks", SavedProgress = "Saved progress", GameRules = "Game rules", Other = "Other events";
        const string FileName = "watch.json";

        /// An event's topics, from its Topic cell ("a; b"); none = Other events.
        public static List<string> TopicsOf(EventSpec e) => Split(e?.topic);
        /// A game rule's topics, the same way (step 4b-f).
        public static List<string> TopicsOf(GameRule r) => Split(r?.topic);
        static List<string> Split(string topic)
        {
            var list = (topic ?? "").Split(';').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            return list.Count > 0 ? list : new List<string> { Other };
        }

        /// Every topic a tester can tick: the sheet's events' topics in the order they first appear, then topics only
        /// game rules have (Playing a level, Chapter rewards, Settings…), Other events, Feature unlocks (when there are
        /// unlocks to check) and Saved progress (when the game can show a level's picture). Step 4b-f: each topic also
        /// holds its game rules (when the game gives readings).
        public static List<WatchTopic> Topics(TrackingPlanSpec plan, bool hasUnlocks, bool canPicture, IList<GameRule> rules = null)
        {
            var list = new List<WatchTopic>();
            WatchTopic Get(string name)
            {
                var t = list.FirstOrDefault(x => x.id == name);
                if (t == null) { t = new WatchTopic { id = name, name = name }; list.Add(t); }
                return t;
            }
            foreach (var e in plan?.events ?? new List<EventSpec>())
            {
                if (e.notTested) continue;
                foreach (var name in TopicsOf(e)) { var t = Get(name); if (!t.events.Contains(e.name)) t.events.Add(e.name); }
            }
            if (hasUnlocks) list.Add(new WatchTopic { id = Unlocks, name = Unlocks, builtin = true });
            if (canPicture) list.Add(new WatchTopic { id = SavedProgress, name = SavedProgress, builtin = true });
            foreach (var r in rules ?? new List<GameRule>())
                foreach (var name in TopicsOf(r)) { var t = Get(name); if (!t.rules.Contains(r.id)) t.rules.Add(r.id); }
            // the sheet's own topics first, then the rules' own, Other events, then the two built-ins
            var order = list.Where(t => !t.builtin && t.id != Other).ToList();
            order.AddRange(list.Where(t => t.id == Other)); order.AddRange(list.Where(t => t.builtin));
            foreach (var t in order) t.about = About(t, rules);
            return order;
        }

        /// What a topic covers, in plain words: its events and the features its rules check.
        static string About(WatchTopic t, IList<GameRule> rules)
        {
            var parts = new List<string>();
            if (t.id == Unlocks) parts.Add("each feature locked or usable at the right level, and its tutorial");
            if (t.id == SavedProgress) parts.Add("a level left mid-way comes back as it was");
            if (t.events.Count > 0) parts.Add("events " + string.Join(", ", t.events));
            var feats = (rules ?? new List<GameRule>()).Where(r => t.rules.Contains(r.id)).SelectMany(r => (r.feature ?? "").Split(';', ',')).Select(s => s.Trim()).Where(s => s.Length > 0).Distinct().ToList();
            if (feats.Count > 0) parts.Add("what the game does: " + string.Join(", ", feats));
            return string.Join(" · ", parts);
        }

        public static List<WatchTopic> Topics() =>
            Topics(QASpecs.Tracking, (QASpecs.Unlocks?.unlocks?.Count ?? 0) > 0, QAGame.Play != null, QAGame.Readings != null ? QASpecs.Levels?.gameRules : null);

        /// Step 4b-f: a game rule is watched when one of its topics is (everything: all; the old Game rules chip: all).
        public static bool WatchesRule(IList<string> watch, GameRule r) => watch == null || watch.Contains(GameRules) || TopicsOf(r).Any(watch.Contains);

        /// Watched? A null list = everything. An event is watched when one of its topics is.
        public static bool Watches(IList<string> watch, string topic) => watch == null || watch.Contains(topic);
        public static bool WatchesEvent(IList<string> watch, TrackingPlanSpec plan, string eventName)
        {
            if (watch == null) return true;
            var e = plan?.Event(eventName);
            return TopicsOf(e).Any(watch.Contains);
        }

        /// In plain words: "Boosters, Saved progress" or "everything".
        public static string Words(IList<string> watch) => watch == null ? "everything" : watch.Count == 0 ? "nothing" : string.Join(", ", watch);

        // ------------------------------------------------------------------ the remembered choice (QAAutomation/watch.json)
        sealed class Saved { public List<string> watch; }
        static string PathOf => Path.Combine(RunJournal.Folder, FileName);

        /// The last choice; null = everything (also when none was saved, or it can't be read).
        public static List<string> Load()
        {
            try { return File.Exists(PathOf) ? JsonConvert.DeserializeObject<Saved>(File.ReadAllText(PathOf))?.watch : null; }
            catch (Exception e) { QALog.Warn("val", "watch.json unreadable, watching everything: " + e.Message); return null; }
        }

        public static void Save(List<string> watch)
        {
            try { Directory.CreateDirectory(RunJournal.Folder); File.WriteAllText(PathOf, JsonConvert.SerializeObject(new Saved { watch = watch })); }
            catch (Exception e) { QALog.Warn("val", "watch.json not saved: " + e.Message); }
        }
    }
}
