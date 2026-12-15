#if QA_AUTOMATION
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace QA.Automation.UnitTests.Scanner
{
    // ---------------------------------------------------------------- code_facts.json (schema qa-code-facts/1.0)
    // Every fact says where it is: "Assets/.../File.cs:line" (prefab facts: the prefab and the line of m_MethodName).

    public sealed class CodeFacts
    {
        public string schema = "qa-code-facts/1.0", game, commit, generatedUtc, unity;
        public List<string> defines = new List<string>(), roots = new List<string>();
        public Dictionary<string, int> counts = new Dictionary<string, int>();
        public List<ConstFact> constants = new List<ConstFact>();
        public List<TrackingFact> tracking = new List<TrackingFact>();
        public List<PrefFact> prefs = new List<PrefFact>();
        public List<ProductFact> products = new List<ProductFact>();
        public List<ButtonFact> buttons = new List<ButtonFact>();
        public List<ListenerFact> listeners = new List<ListenerFact>();
        public List<LevelFact> levels = new List<LevelFact>();
        public List<ChapterFact> chapters = new List<ChapterFact>();
        public List<UnparsedFact> unparsed = new List<UnparsedFact>();
        public CrossCheck crossCheck = new CrossCheck();
        public int forwarders, filesParsed;
    }

    public sealed class ConstFact { public string name, kind, type, value, where, source, sourceValue; }
    public sealed class TrackingFact
    {
        public string @event, eventFrom, where, sink, method;
        public string pattern;                     // WP-PICK: a name built at runtime from a known format, e.g. "retained_user_day_{0}"
        public bool allAgents;                     // the call passes allAgents: true (Firebase and Adjust)
        public List<EntryFact> entries = new List<EntryFact>();
        public List<PathFact> paths = new List<PathFact>();
    }
    public sealed class EntryFact { public string param, where, guard; }
    public sealed class PathFact
    {
        public List<string> origins = new List<string>(), callers = new List<string>();
        public Dictionary<string, ParamValueFact> @params = new Dictionary<string, ParamValueFact>();
        public string note;
        [Newtonsoft.Json.JsonIgnore] public List<string> originIds = new List<string>();
    }
    public sealed class ParamValueFact { public string sent, value, type, how, where; [Newtonsoft.Json.JsonIgnore] public CVal raw; }
    public sealed class PrefFact { public string key, pattern, op, where; }
    public sealed class ProductFact { public string id, title, type, price, where; public List<string> payout = new List<string>(); }
    public sealed class ButtonFact { public string prefab, path, method, target, where; public bool resolves; }
    public sealed class ListenerFact { public string where, text; }
    public sealed class LevelFact { public int id, rows, cols, fossils, colours; public string file; }
    public sealed class ChapterFact { public int id; public string name, where; public List<int> levels = new List<int>(); }
    public sealed class UnparsedFact { public string where, what; }
    public sealed class CrossCheck
    {
        public int constants, agree, ambiguous; public List<string> disagree = new List<string>();     // ambiguous: two types share the simple name, not compared
        public int sourceOnly, reflectionOnly;
    }

    // ---------------------------------------------------------------- game bindings (the adapter part of the scanner)

    public enum UnlockPolarity { Unlocked, Locked }        // the bound condition is true when the feature is unlocked / locked

    public sealed class UnlockBinding
    {
        public string Constant;          // "GameConfigs.LEVEL_UNLOCK_HINT_BOOSTER"
        public UnlockPolarity Polarity;
        public string File;              // file name where the condition that uses the constant lives, e.g. "GameplayUI.cs"
        public string LabelMember;       // "_txtLvUnlockHint.text" or null
        public string TutorialFile;      // file where the tutorial's level condition uses the same constant, or null
        public string TutorialPrefKey;   // "PlayerPrefsVar.TutBoosterHint" or null
    }

    public sealed class EntryBinding
    {
        public string Prefab;            // "Assets/.../RemoveAdsPopupUI.prefab"
        public string OpenerType, OpenerMethod;   // what shows the popup: RemoveAdsPopupUIManager.ShowUI
        public string Method;            // a button method that must be bound for the entry to be reachable, or null
    }

    public sealed class SinkBinding { public int NameArg, ParamsArg = -1; public string[] ExcludeReceivers = new string[0]; }   // e.g. Adjust.TrackEvent is the Adjust SDK, not the game's analytics API

    /// What the scanner needs to know about one game (keep game knowledge here, not in the scanner, RULES R5).
    public interface IScanBindings
    {
        string Game { get; }
        IReadOnlyList<string> SourceRoots { get; }         // folders under the project, e.g. "Assets/DinoDoku"
        IReadOnlyList<string> PrefabRoots { get; }
        IReadOnlyList<string> DefinesDropped { get; }      // Editor-only or QA defines the shipped game doesn't have
        IReadOnlyList<string> DefinesAdded { get; }        // the target platform, e.g. UNITY_ANDROID
        IReadOnlyDictionary<string, SinkBinding> Sinks { get; }
        IReadOnlyCollection<string> LevelNames { get; }
        int MaxLevel { get; }
        UnlockBinding Unlock(string feature);
        EntryBinding EntryPoint(string screen);
        IReadOnlyList<string> ActionOrigins(string action);   // method ids whose paths belong to a scenario action
        string FlagOwner { get; }                              // members of this type are the save flags, e.g. "UserData"
        IReadOnlyList<string> AdsGateFiles { get; }
        string IapCatalog { get; }
        string LevelsFolder { get; }
        string ChaptersFolder { get; }
        string KnownIssue(string expectationId);
        /// WP-PICK: template code the game never runs (KB section 15): files or folders, project-relative. Its events are
        /// listed in the event catalog as "never sent: unused code".
        IReadOnlyList<string> UnusedCode { get; }
    }

    /// Output masking (RULES R11, "never print keys, tokens or receipts"): values are used for the comparison but
    /// never written to a file or a log when the name or the value looks like a secret.
    public static class Secrets
    {
        static readonly Regex s_name = new Regex(@"(?i)(key|token|secret|passw|salt|encrypt|receipt|licen[cs]e|signature|cert|auth|credential|private)");
        static readonly Regex s_value = new Regex(@"^[A-Za-z0-9+/=_\-]{20,}$");
        public const string Masked = "(masked)";
        public static bool NameLooksSecret(string name) => name != null && s_name.IsMatch(name);
        public static bool ValueLooksSecret(string v) => v != null && s_value.IsMatch(v) && v.Any(char.IsDigit) && v.Any(char.IsLetter);
        public static string Mask(string name, string value) => NameLooksSecret(name) || ValueLooksSecret(value) ? Masked : value;
        public static string MaskValue(string value) => ValueLooksSecret(value) ? Masked : value;
    }
}
#endif
