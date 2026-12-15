using System.Collections.Generic;

namespace QA.Automation
{
    // WP-AUTO step 4b-e (SIGNATURE_INDEX section 22): what a game gives so its rules can be judged while a person plays.
    // The adapter fills it from the game map's displays, happenings and stored sections (generated, D-067); Core judges
    // (GameRulesEngine) without knowing the game. Nothing here writes to the game.

    /// One value a rule may name, and which readings it has.
    public sealed class RuleFeature
    {
        public string id, name;
        public bool screen, save, stored;
        /// The tracking event that carries the new value (null = none), its parameter and the params that pick it.
        public string eventName, eventParam;
        public Dictionary<string, string> eventMatch;
        public bool HasEvent => eventName != null;
        /// The screens it is drawn on.
        public List<string> screens = new List<string>();
    }

    /// Something that happens, as the phone notices it without reading the value being judged.
    /// by: button (an action id in what) | event (an event name) | cells (fossil | wrong) | popup (a screen id).
    /// ifCond: "<feature>>N", "<feature>=N" or "<saved key>=N", read just before. judgeOn: the screen the readings after are
    /// taken on (null = any). cancelOn: an event that makes the moment moot (e.g. the level started again).
    public sealed class RuleHappening
    {
        public string word, by, what, ifCond, judgeOn, cancelOn;
        /// The judge screen must be left and shown again before the readings after are taken (Back to Home, then Play).
        public bool comeBack;
        public Dictionary<string, string> eventMatch;
    }

    /// One look at the game: the screen on top, each feature as drawn (null = not on screen now) and as in the save,
    /// the saved keys a condition reads, and the board's shown fossils and red X's (-1 = no board).
    public sealed class GameLook
    {
        public double t;
        public string screen;
        public int level = -1, fossilsShown = -1, wrongShown = -1;
        public Dictionary<string, int?> onScreen = new Dictionary<string, int?>();
        public Dictionary<string, int?> inSave = new Dictionary<string, int?>();
        /// How the screen value was read ("TxtHint '2'", "2 of 2 hearts shown"), for the detail.
        public Dictionary<string, string> how = new Dictionary<string, string>();
        public Dictionary<string, int> prefs = new Dictionary<string, int>();
        /// The same per screen (screen id -> feature -> value), for a feature drawn on more than one screen (Level).
        /// how is keyed "screen/feature" there.
        public Dictionary<string, Dictionary<string, int?>> onScreenAt = new Dictionary<string, Dictionary<string, int?>>();

        public int? Screen(string f) => onScreen.TryGetValue(f, out var v) ? v : null;
        public int? Save(string f) => inSave.TryGetValue(f, out var v) ? v : null;
    }

    public interface IGameReadings
    {
        IReadOnlyList<RuleFeature> Features { get; }
        IReadOnlyList<RuleHappening> Happenings { get; }
        GameLook Look(double t);
        /// The stored copy now (the save as written to the phone's storage, read back with the game's own reader); null =
        /// none or unreadable. Slower than Look: read once per judged row.
        int? Stored(string feature);
        /// The game's buttons pressed since the last call (action ids, in order). The adapter listens on the game's own
        /// buttons (a listener added at run time; no game file changes).
        List<string> TakePresses();
    }
}
