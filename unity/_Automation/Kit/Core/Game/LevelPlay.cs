using System.Collections;

namespace QA.Automation
{
    /// WP-AUTO step 3b (D-069, SIGNATURE_INDEX section 14.1): what a test template needs to play levels on any game. The
    /// screens and the play button are the game map's roles (generated); starting level N uses the game's own start states
    /// (fixtures); winning is the game's own hook. The adapter implements it and sets QAGame.Play at boot.
    public interface ILevelPlay
    {
        /// The levels the game ships (the game map's level count).
        int LevelCount { get; }
        /// The saved level now (the level Play starts), -1 before the save is loaded.
        int Level { get; }
        string HomeScreen { get; }
        string GameplayScreen { get; }
        string WinScreen { get; }
        /// The action that starts the current level from Home (canonical action id, IGameDriver).
        string PlayAction { get; }
        /// The action that leaves the win popup.
        string WinExitAction { get; }
        /// The level on screen takes input (loaded, nothing blocking it).
        bool LevelReady { get; }
        /// The game has level N to play (its own check; past the last level a game shows a notice instead). Step 4 (owner
        /// 2026-10-13): a level in the Levels list that the game lacks fails at once, in words.
        bool LevelExists(int level);
        /// The fixtures (';'-separated, IStateFixtures) that make level N the next one to play, with the tutorials out of
        /// the way, except freshTutorial (a tutorial feature id such as "tut.booster_hint", or null): that one is left
        /// not done, so the game shows it where it should. Applied on Home.
        string StartFixture(int level, string freshTutorial);
        /// Goes through the tutorial on screen the way a player does (a hook: tap what it points at, "Got it"), until the
        /// level takes input again.
        IEnumerator FinishTutorial(QAContext ctx, string tutorial);
        /// Wins the level on screen (a hook: every game wins differently). Returns once the win is made; the win popup
        /// comes by itself.
        IEnumerator WinLevel(QAContext ctx);
        /// WP-TRUST T4 (D-072): the boosters a player can use in a level (feature ids of the game map's unlocks with a
        /// button, e.g. "booster.hint"), in the map's order.
        System.Collections.Generic.IReadOnlyList<string> Boosters { get; }
        /// Uses one booster on the open level the way a player does (a hook: tap its button, and whatever the game asks
        /// next); returns once the game took it (its count went down).
        IEnumerator UseBooster(QAContext ctx, string booster);
        /// The lose popup (the game map's roles.lose) and its button that starts the level again (roles.loseRestart);
        /// null when the game map has none.
        string LoseScreen { get; }
        string RestartAction { get; }
        /// Loses the open level the game's own way (a hook: DinoDoku taps wrong cells until the hearts run out); returns
        /// once the lose popup is on screen.
        IEnumerator LoseLevel(QAContext ctx);
        /// WP-AUTO step 3e (D-074): the action that leaves the open level for Home (the gameplay screen's back button in the
        /// game map); null when the map has none.
        string LeaveAction { get; }
        /// Makes progress on the open level without winning it, the way a player does (a hook): finds this many fossils
        /// (the game's goals), marks this many cells and loses this many hearts with wrong moves; returns once the board shows
        /// it. WP-AUTO step 4b-c: a Saved progress case says how much; the built-in tests play 1, 1, 1. Throws
        /// QACaseException when the level allows less (finding them all would win it, losing every heart would end it).
        IEnumerator PlayMoves(QAContext ctx, int fossils, int marks, int heartsLost);
        /// WP-AUTO step 4b-c: the facts a Level case may check, by the tester's word (the game map's levelFacts).
        System.Collections.Generic.IReadOnlyList<LevelFact> Facts { get; }
        /// What the open level shows now: the level, the hearts, the progress in words and every cell as it is drawn.
        LevelPicture Picture();
        /// Ads switched on in the game, null when it can't be read.
        bool? AdsOn { get; }
        /// Switches the game's ads off the way a tester would (CHEAT builds), for an unattended run (D-069).
        IEnumerator SwitchAdsOff(QAContext ctx);
    }

    /// A fact a tester can check on a level (WP-AUTO step 4b-c): a number the game holds (Read) or a popup (Screen) with
    /// the button that claims it (Claim).
    public sealed class LevelFact
    {
        public string Word, Screen, Claim;
        public System.Func<int?> Read;
        public bool IsPopup => Screen != null;
    }

    /// A test case asks for something the level can't give (WP-AUTO step 4b-c): the row is wrong, not the game.
    public sealed class QACaseException : System.Exception { public QACaseException(string message) : base(message) { } }
}
