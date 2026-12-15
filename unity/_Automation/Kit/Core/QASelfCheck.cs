using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using UnityEngine;

namespace QA.Automation
{
    /// Boot-time self-checks (spike S4, EXECUTION_PLAN WP-02; later CONTRACT-*). Each check logs one line:
    ///   [QA][boot] check <name>: OK|FAIL|PENDING <detail>
    /// and the run ends with "[QA][boot] boot summary: n/m OK". Adapters register game-side checks; a check
    /// returns null while the game isn't ready yet (retried every second for up to RetrySeconds).
    public static class QASelfCheck
    {
        public const string Module = "boot";
        public const float StartDelaySeconds = 3f;
        public const float RetrySeconds = 60f;

        static readonly List<KeyValuePair<string, Func<string>>> s_checks = new List<KeyValuePair<string, Func<string>>>();
        static readonly List<string> s_adapterSignals = new List<string>();
        static readonly Dictionary<string, (bool ok, string detail)> s_results = new Dictionary<string, (bool, string)>();

        /// WP-AUTO step 3 (CONTRACT-PROBE-001): each boot check's outcome once RunAll has finished (Done).
        public static IReadOnlyDictionary<string, (bool ok, string detail)> Results => s_results;
        public static bool Done { get; private set; }

        /// Adds a check. Return a detail string for OK, null for "not ready yet", throw for FAIL.
        public static void Register(string name, Func<string> check) => s_checks.Add(new KeyValuePair<string, Func<string>>(name, check));

        /// Called by an adapter bootstrap to prove that its [RuntimeInitializeOnLoadMethod] survived Beebyte.
        public static void SignalAdapter(string adapter) { s_adapterSignals.Add(adapter); QALog.Info(Module, $"adapter bootstrap ran: {adapter}"); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void BeforeSceneLoad()
        {
            LogProbe.Install();                        // before any game Awake, so the game's boot lines are seen
            QALog.Info(Module, $"core bootstrap BeforeSceneLoad (QA.Automation.Core {typeof(QASelfCheck).Assembly.GetName().Version}, Unity {Application.unityVersion}, {Application.platform})");
            var allowSpec = SpecStore.Json("allowlist");                       // { "spec": "allowlist", "entries": [...] }
            var allow = allowSpec?["entries"]?.ToObject<List<AllowlistEntry>>();
            if (allow != null) { Allowlist.Replace(allow); QALog.Info(Module, $"allowlist spec loaded: {allow.Count} entries"); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AfterSceneLoad()
        {
            var go = new GameObject("QA.Automation.Boot") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<QABootRunner>();
            QARunner.Ensure();
            QAConsole.Register();
        }

        internal static IEnumerator RunAll()
        {
            yield return new WaitForSecondsRealtime(StartDelaySeconds);

            var all = new List<KeyValuePair<string, Func<string>>>
            {
                new KeyValuePair<string, Func<string>>("core.names_unobfuscated", CheckCoreNames),
                new KeyValuePair<string, Func<string>>("core.json_roundtrip", CheckJsonRoundTrip),
                new KeyValuePair<string, Func<string>>("core.attribute_discovery", CheckAttributeDiscovery),
                new KeyValuePair<string, Func<string>>("adapter.bootstrap_ran", () => s_adapterSignals.Count > 0 ? string.Join(",", s_adapterSignals) : throw new Exception("no adapter called SignalAdapter: its [RuntimeInitializeOnLoadMethod] did not run (Beebyte rename or stripping?)")),
            };
            all.AddRange(s_checks);

            int ok = 0;
            foreach (var c in all)
            {
                string detail = null; string error = null;
                var deadline = Time.realtimeSinceStartup + RetrySeconds;
                while (true)
                {
                    try { detail = c.Value(); error = null; }
                    catch (Exception e) { error = e.GetType().Name + ": " + e.Message; }
                    if (detail != null || error != null || Time.realtimeSinceStartup > deadline) break;
                    yield return new WaitForSecondsRealtime(1f);
                }
                if (error != null) QALog.Error(Module, $"check {c.Key}: FAIL {error}");
                else if (detail == null) QALog.Warn(Module, $"check {c.Key}: PENDING not ready after {RetrySeconds}s");
                else { ok++; QALog.Info(Module, $"check {c.Key}: OK {detail}"); }
                s_results[c.Key] = (error == null && detail != null, error ?? detail ?? $"not ready after {RetrySeconds}s");
            }
            Done = true;
            var line = $"boot summary: {ok}/{all.Count} OK";
            if (ok == all.Count) QALog.Info(Module, line); else QALog.Error(Module, line);
        }

        // Beebyte must not have processed our assembly: type and member names are what we wrote.
        static string CheckCoreNames()
        {
            var t = typeof(QASelfCheck);
            if (t.FullName != "QA.Automation.QASelfCheck") throw new Exception($"Core type renamed to '{t.FullName}'");
            if (t.GetMethod(nameof(Register)) == null) throw new Exception("Core method Register renamed");
            return $"{t.FullName} in {t.Assembly.GetName().Name}";
        }

        // Specs and reports are JSON mapped onto Core DTOs (RULES R5.5): field names must survive the build.
        static string CheckJsonRoundTrip()
        {
            const string json = "{\"schema\":\"qa-spec/1.0\",\"spec\":\"tracking_plan\",\"game\":\"dinodoku\",\"events\":[{\"name\":\"game_over\",\"params\":[{\"name\":\"context\",\"required\":true,\"rule\":\"in:-1|0|1\"}]}]}";
            var viaNewtonsoft = JsonConvert.DeserializeObject<SpikeSpecDto>(json);
            var viaUnity = JsonUtility.FromJson<SpikeSpecDto>(json);
            foreach (var dto in new[] { viaNewtonsoft, viaUnity })
            {
                if (dto == null || dto.schema != "qa-spec/1.0" || dto.events == null || dto.events.Count != 1 ||
                    dto.events[0].@params[0].rule != "in:-1|0|1" || !dto.events[0].@params[0].required)
                    throw new Exception("DTO fields not mapped: " + JsonConvert.SerializeObject(dto));
            }
            var back = JsonConvert.SerializeObject(viaNewtonsoft);
            if (!back.Contains("\"rule\":\"in:-1|0|1\"")) throw new Exception("serialize lost fields: " + back);
            return "Newtonsoft + JsonUtility map and write back all fields";
        }

        // Tests are found by attribute across all loaded assemblies, including renamed Assembly-CSharp types.
        static string CheckAttributeDiscovery()
        {
            var found = new List<string>();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(x => x != null).ToArray(); }
                foreach (var t in types)
                {
                    var a = t.GetCustomAttribute<QATestAttribute>();
                    if (a != null) found.Add($"{a.Id}={t.FullName}@{asm.GetName().Name}");
                }
            }
            found.Sort(StringComparer.Ordinal);
            var ids = string.Join(" ", found);
            foreach (var expected in new[] { "CONTRACT-SPIKE-001", "CONTRACT-SPIKE-002" })
                if (!ids.Contains(expected + "=")) throw new Exception($"{expected} not found (stripped?). Found: [{ids}]");
            return $"{found.Count} test type(s): {ids}";
        }

        [Serializable] public class SpikeSpecDto { public string schema; public string spec; public string game; public List<SpikeEventDto> events; }
        [Serializable] public class SpikeEventDto { public string name; public List<SpikeParamDto> @params; }
        [Serializable] public class SpikeParamDto { public string name; public bool required; public string rule; }
    }

    /// Hidden runner that drives the boot checks on a coroutine (MonoBehaviour: survives across scenes).
    public sealed class QABootRunner : MonoBehaviour
    {
        void Start() => StartCoroutine(QASelfCheck.RunAll());
    }
}
