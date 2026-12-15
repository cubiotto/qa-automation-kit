using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace QA.Automation
{
    // Typed views of the qa-spec/1.0 files (SIGNATURE_INDEX sections 3.3 and 5.1). The same files are written by
    // Import-Specs.ps1 (CSV) and by the Live Validator's editor, and read by the Validator and the automated suites.
    // Core is not obfuscated (D-030), so Newtonsoft maps these by field name.

    public sealed class TrackingPlanSpec
    {
        public string schema, game, spec, source; public int revision; public string editedBy, editedUtc;
        public List<EventSpec> events = new List<EventSpec>();
        public List<ScenarioSpec> scenarios = new List<ScenarioSpec>();
        /// Exact name first, then a pattern event ("retained_user_day_{N}", WP-PICK).
        public EventSpec Event(string name) => events.FirstOrDefault(e => e.name == name) ?? events.FirstOrDefault(e => EventNames.IsPattern(e.name) && EventNames.Matches(e.name, name));

        /// WP-PICK (D-063): the values pre-filled from the code that no QA has confirmed or edited yet, one per row
        /// ("event.param", or "event" for an event without params). Not-tested events are left out.
        public List<string> ToCheck() =>
            events.Where(e => !e.notTested).SelectMany(e => e.@params.Count == 0
                ? (e.checkByHand ? new[] { e.name } : new string[0])
                : e.@params.Where(p => p.checkByHand).Select(p => e.name + "." + p.name)).ToList();
    }

    public sealed class EventSpec
    {
        public string name, description, row, source;            // source: only on an event without params (WP-PICK)
        public bool notTested, checkByHand;                      // D-064: unticked, kept; D-063: from the code, check by hand
        public string topic;                                     // step 4b-d: what a Live Check can watch ("a; b" for two)
        public List<ParamSpec> @params = new List<ParamSpec>();
    }

    public sealed class ParamSpec
    {
        public string name, type, rule, ruleOrigin, possibleValue, description, source, row;
        public bool required, checkByHand;                       // checkByHand: pre-filled from the code (D-063)
        public List<ParamCondition> conditions = new List<ParamCondition>();
    }

    public sealed class ParamCondition
    {
        public ConditionWhen when; public string then;
        public override string ToString() => $"when {when?.param} = {when?.equals} then {then}";
    }

    public sealed class ConditionWhen { public string param; public string equals; }

    public sealed class ScenarioSpec
    {
        public string id, title, fixture, note;                    // title: the test case's readable name (D-060)
        public List<ScenarioStep> steps = new List<ScenarioStep>();
    }

    public sealed class ScenarioStep
    {
        public string step, action, row;
        public List<ScenarioExpect> expects = new List<ScenarioExpect>();
    }

    public sealed class ScenarioExpect { public string @event, param, rule, note, row; }

    public sealed class UnlockFlowSpec
    {
        public string schema, game, spec, source; public int revision; public string editedBy, editedUtc;
        public List<UnlockSpec> unlocks = new List<UnlockSpec>();
    }

    public sealed class UnlockSpec
    {
        public string feature; public int unlockLevel; public int? untilLevel;
        public string before, after, lockedLabel, tutorial, source, note, row;
    }

    /// iap_spec (RULES R15.9, D-045): what the purchase path and its results must look like.
    public sealed class IapSpec
    {
        public string schema, game, spec, source; public int revision; public string editedBy, editedUtc;
        public List<IapProduct> products = new List<IapProduct>();
        public List<IapEntryPoint> entryPoints = new List<IapEntryPoint>();
        public Dictionary<string, IapOutcome> outcomes = new Dictionary<string, IapOutcome>();
        public IapAdsRule adsWithRemoveAds;
    }

    public sealed class IapProduct { public string id, type, payout, title, priceRule, source; }
    public sealed class IapEntryPoint { public string screen, path, product, reachableByPlayer, source, note; }
    public sealed class IapOutcome
    {
        public string notice, source, note;
        public Dictionary<string, string> flags = new Dictionary<string, string>();          // flag -> rule, e.g. "HasBoughtRemoveAds": "=True"
        public List<string> events = new List<string>();                                    // tracking events expected (judged by tracking_plan)
    }
    public sealed class IapAdsRule { public string interstitial, banner, knownIssue, source; }

    /// level_spec (D-056): the level files the game ships and the rules every level keeps. Read by the unit tests
    /// (WP-U2, SIGNATURE_INDEX section 10); not judged live by the Validator.
    public sealed class LevelSpec
    {
        public string schema, game, spec, source; public int revision; public string editedBy, editedUtc;
        public LevelRange range;
        public List<LevelRule> rules = new List<LevelRule>();
        public List<LevelRow> levels = new List<LevelRow>();
        /// WP-AUTO step 4b-c (SIGNATURE_INDEX section 20): the testers' Saved progress cases and Level cases (sheet tabs
        /// Saved_progress_cases and Level_cases); the phone runs them as REG-RC-<id> and LVL-TC-<id>.
        public List<ResumeCase> resumeCases = new List<ResumeCase>();
        public List<LevelCase> levelCases = new List<LevelCase>();
        /// WP-AUTO step 4b-e (SIGNATURE_INDEX section 22): the sheet tab Game_rules, judged in a Live Check watching Game rules.
        public List<GameRule> gameRules = new List<GameRule>();
    }
    /// One game rule: when (a happening word of the game map) the feature(s) (names or ids, "; " between) change as
    /// Change says (-1, +1, =2, same, flips, +<feature shown>, or a Tracking rule kind), and the Readings agree
    /// (screen, save, stored, event; empty = all the feature has). waitSec: how long the screen may still move (null = 1).
    public sealed class GameRule { public string id, feature, when, change, readings, topic, note, row; public double? waitSec; }
    /// One Saved progress case: the level (N = level 1, never played), what is played before leaving, how the level is
    /// left (home, app, close), and what must come back (null = as just before leaving).
    public sealed class ResumeCase
    {
        public string id, title, level, leave, board, gameStart, note, row;
        public int fossils, marks, hearts;
        public int? awaySec, levelAfter, heartsAfter, fossilsAfter;
    }
    /// One Level case: a level and the facts it must show, each at its moment (opened, won, home after win, reward claimed).
    public sealed class LevelCase { public string id, title, row; public int level; public List<LevelCaseCheck> checks = new List<LevelCaseCheck>(); }
    public sealed class LevelCaseCheck { public string when, check, expected, note, row; }
    public sealed class LevelRange { public int first, last; public string path, row, source; }
    public sealed class LevelRule { public string id, check, row, source; }
    public sealed class LevelRow { public int id, size; public string row, source; }

    /// Typed specs, cached until SpecStore changes them. Null when the spec isn't there (Editor without a build).
    public static class QASpecs
    {
        static TrackingPlanSpec s_tracking; static UnlockFlowSpec s_unlocks; static IapSpec s_iap; static LevelSpec s_levels; static TestSettingsSpec s_settings;
        static bool s_loaded;

        public static TrackingPlanSpec Tracking { get { Load(); return s_tracking; } }
        public static UnlockFlowSpec Unlocks { get { Load(); return s_unlocks; } }
        public static IapSpec Iap { get { Load(); return s_iap; } }
        /// The levels the game ships and the rules they keep (level_spec, D-056); the LVL template plays them (D-071).
        public static LevelSpec Levels { get { Load(); return s_levels; } }
        /// The run's own settings (test_settings, D-076): read through QARunSettings.
        public static TestSettingsSpec TestSettings { get { Load(); return s_settings; } }

        /// The event catalog baked into this automation build (WP-PICK, D-064); null when the build has none (Editor).
        public static EventCatalog Catalog
        {
            get
            {
                if (s_catalogRead) return s_catalog;
                s_catalogRead = true;
                string text = null;
                try { text = SpecStore.BakedText("event_catalog"); } catch (Exception e) { QALog.Warn("spec", "event_catalog unreadable: " + e.Message); }
                if (text != null)
                    try { s_catalog = JsonConvert.DeserializeObject<EventCatalog>(text); }
                    catch (Exception e) { QALog.Error("spec", "event_catalog can't be read: " + e.Message); }
                return s_catalog;
            }
        }
        static EventCatalog s_catalog; static bool s_catalogRead;
        /// SELF tests set a catalog of their own (null puts the baked one back).
        internal static void UseCatalog(EventCatalog c) { s_catalog = c; s_catalogRead = c != null; }

        public static void Reload() { s_loaded = false; s_tracking = null; s_unlocks = null; s_iap = null; s_levels = null; s_settings = null; }

        static void Load()
        {
            SpecStore.PollForNewCopies();   // a copy pushed by Sync on the PC reloads these (WP-UX step 7)
            if (s_loaded) return;
            s_loaded = true;
            s_tracking = Parse<TrackingPlanSpec>("tracking_plan");
            s_unlocks = Parse<UnlockFlowSpec>("unlock_flow");
            s_iap = Parse<IapSpec>("iap_spec");
            s_levels = Parse<LevelSpec>("level_spec");
            s_settings = Parse<TestSettingsSpec>("test_settings");
        }

        static T Parse<T>(string name) where T : class
        {
            var text = SpecStore.Text(name);
            if (text == null) return null;
            try { return JsonConvert.DeserializeObject<T>(text); }
            catch (Exception e) { QALog.Error("spec", $"{name} ({SpecStore.Origin(name)}) can't be read: {e.Message}"); return null; }
        }

        public static string Describe() =>
            string.Join(" | ", new[] { "tracking_plan", "unlock_flow", "iap_spec" }.Select(n => $"{n} {SpecStore.Origin(n)}")) +
            (Tracking != null ? $" | {Tracking.events.Count} events, {Tracking.events.Sum(e => e.@params.Count)} params, {Tracking.scenarios.Count} scenarios" : "") +
            (Unlocks != null ? $", {Unlocks.unlocks.Count} unlocks" : "") +
            (Iap != null ? $", {Iap.products.Count} IAP product(s)" : "") +
            (Tracking != null && Tracking.ToCheck().Count > 0 ? $", {Tracking.ToCheck().Count} value(s) from the code to check" : "") +
            (Catalog != null ? $" | event catalog: {Catalog.events.Count} events in the code" : " | no event catalog in this build");
    }
}
