using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace QA.Automation
{
    /// Everything game-specific sits behind these interfaces (RULES R12.1). Core never names a game type; the game
    /// adapter (Assembly-CSharp, #if QA_AUTOMATION) implements them and sets QAGame.Adapter at boot.
    public interface IGameAdapter
    {
        string GameId { get; }
        IScreenMap Screens { get; }
        IGameDriver Driver { get; }
        IStateFixtures Fixtures { get; }
        IStateSnapshot State { get; }
    }

    public static class QAGame
    {
        public static IGameAdapter Adapter;
        public static bool Ready => Adapter != null;
        /// How to play this game's levels (WP-AUTO step 3b, D-069); null when the adapter gives none.
        public static ILevelPlay Play;
        /// What the game's rules read (WP-AUTO step 4b-e); null when the adapter gives none.
        public static IGameReadings Readings;
    }

    /// Screen ids are canonical (KB section 5), e.g. "screen.home", "popup.win".
    public interface IScreenMap
    {
        IReadOnlyList<string> KnownScreens { get; }
        /// The screen on top now, or null while the game UI isn't up.
        string CurrentScreen();
        bool IsVisible(string screenId);
        /// Current screen plus the game types behind it, for logs.
        string Describe();
    }

    public sealed class ActionArgs
    {
        public int Row, Col;
        public string Value;
        public static ActionArgs Cell(int row, int col) => new ActionArgs { Row = row, Col = col };
        public override string ToString() => Value ?? $"({Row},{Col})";
    }

    public interface IGameDriver
    {
        /// Canonical action ids (SIGNATURE_INDEX section 4.3).
        IReadOnlyList<string> Actions { get; }
        IEnumerator Do(QAContext ctx, string actionId, ActionArgs args = null, InputLevel level = InputLevel.LInput);
        GameSnapshot Snapshot();
    }

    /// A key/value picture of the game state (canonical keys like "level", "hearts", "screen").
    public sealed class GameSnapshot
    {
        public readonly Dictionary<string, object> Values = new Dictionary<string, object>();
        public object this[string key] { get => Values.TryGetValue(key, out var v) ? v : null; set => Values[key] = value; }
        public T Get<T>(string key, T fallback = default) => Values.TryGetValue(key, out var v) && v is T t ? t : fallback;
        public override string ToString() => string.Join(" | ", Values.Select(kv => kv.Key + "=" + Format(kv.Value)));
        static string Format(object v) => v is double d ? d.ToString("0.##", CultureInfo.InvariantCulture) : v is bool b ? (b ? "true" : "false") : v?.ToString() ?? "null";
    }

    public enum FixtureTiming { NextLaunch, InSession }

    /// Named starting states (RULES R7.1). A test's Fixture attribute may list several, separated by ';'.
    public interface IStateFixtures
    {
        IReadOnlyList<string> Ids { get; }                    // patterns allowed, e.g. "level_<N>"
        FixtureTiming TimingOf(string id);
        IEnumerator Apply(QAContext ctx, string id);
        /// WP-UX F1: the fixture list that sets a test case's start state up (SPEC_AUTHORING fixture names such as
        /// "level_N_first_play", "fresh_install"), given the level the game is on; null when it can't be set up.
        string ForStartState(string startState, int currentLevel);
    }

    /// The game's save, captured before fixtures change it and put back when the run ends (RULES R7.2).
    public interface IStateSnapshot
    {
        /// Opaque text (may hold the game's encrypted save values: never logged, never in a report).
        string Capture();
        /// Puts the captured state back. ctx is null when restoring at boot after a kill.
        IEnumerator Restore(QAContext ctx, string data);
        /// One line for logs: what was captured (key names and counts only).
        string Describe(string data);
    }

    public static class FixtureList
    {
        public static string[] Split(string fixture) =>
            string.IsNullOrWhiteSpace(fixture) ? new string[0] : fixture.Split(';').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
    }
}
