#if QA_AUTOMATION
using System;
using System.Collections.Generic;

namespace QA.Automation.UnitTests.DataDriven
{
    /// The only game-specific surface of the data-driven templates (RULES R12.1, SIGNATURE_INDEX section 10). The
    /// templates know nothing about DinoDoku; a new game writes one IUnitBindings, as with the Code Scanner.
    public interface IUnitBindings
    {
        string Game { get; }

        /// A fresh stand-in game for one tracking case (Edit Mode, no SDK start). Dispose puts back everything.
        IUnitGame NewGame();
        /// One trigger per call site that sends the event, in the order the game's code lists them.
        IReadOnlyList<TrackingTrigger> TrackingTriggers(string eventName);
        /// The calls the game makes for a scenario action ("level.win", "app.unfocus", …), or null when unbound.
        ScenarioActionBinding ScenarioAction(string action);
        /// The level and the tutorial state a scenario's fixture means (e.g. level_N_first_play, fresh_install).
        ScenarioFixture Fixture(string fixture);

        /// Why a feature can't be run alone (RULES R16.3) and its testability id, or null when it can.
        string UnlockNotRunnable(string feature, out string testability);
        /// The state the game's own function gives a feature at each level.
        List<UnlockUnitFact> Unlock(string feature, IEnumerable<int> levels);
        /// Whether the game's own tutorial check says the tutorial shows at that level (null = not bound).
        bool? TutorialShows(string tutorial, int level, bool doneBefore);

        LevelGrid LoadLevel(int id);
        bool LevelExists(int id);

        CatalogProduct Product(string productId);

        /// A finding already proven for this expectation id (same ids as the Code Scanner), or null.
        string KnownIssue(string expectationId);
    }

    public interface IUnitGame : IDisposable
    {
        /// Simulated clock (seconds since Start). PlaySeconds moves it and the game's own start time together.
        double Now { get; }
        void Start(int level, bool firstPlay, bool tutorialsDone);
        void PlaySeconds(double seconds);
        /// What the recorder agent received through the game's AnalyticsManager, in order.
        IReadOnlyList<CapturedEvent> Captured { get; }
        /// "=state.<field>" for rules (RULES R15.4 vocabulary).
        string State(string field);
    }

    public sealed class TrackingTrigger
    {
        public string Id, Event, CallSite, Note;
        /// The call site as the Code Scanner names a path's first origin ("File.cs:line"), for the cross-check (WP-U2b).
        public string Origin;
        public Action<IUnitGame> Run;
        public override string ToString() => $"{Id} ({CallSite})";
    }

    public sealed class ScenarioActionBinding
    {
        public string Action, CallSite;
        public Action<IUnitGame, string> Run;     // the action's argument (e.g. "N" or "1" of level.load)
        public ValSignal? Signal; public string SignalScreen;
    }

    public sealed class ScenarioFixture { public int Level; public bool FirstPlay = true; public bool TutorialsDone = true; public string How; }

    public sealed class UnlockUnitFact
    {
        public string Feature; public int Level;
        public string Code, CodeHow;               // the state the game's function produced
        public string Label;                       // the lock's label text, when the lock is shown
        public string NotRunnable, Testability;    // why the feature can't be run alone (RULES R16.3)
    }

    public sealed class LevelGrid
    {
        public int Id, Rows, Cols, NullCells;
        public int[,] Colour; public bool[,] Fossil;
        public string Error, How;
    }

    public sealed class CatalogProduct
    {
        public bool Found, Selling, RemovesAds;
        public string Id, Title, StoreType, Price, How;
        public List<string> Payout = new List<string>();
    }
}
#endif
