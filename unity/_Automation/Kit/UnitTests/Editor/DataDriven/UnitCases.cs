#if QA_AUTOMATION
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace QA.Automation.UnitTests.DataDriven
{
    /// Test-case factory for the data-driven templates (WP-U2, SIGNATURE_INDEX section 10). Every expectation row is one
    /// case named "<spec> r<rev> <row> <what>" (RULES R16.6). The properties sit on each case: the NUnit XML of a
    /// parameterized method keeps method-level properties on the suite, and Invoke-UnitTests.ps1 reads the cases.
    public static class UnitCases
    {
        public const string KnownIssueProperty = "KnownIssue";
        public const string TestabilityProperty = "Testability";

        public static TestCaseData Case(string id, string spec, string row, string what, string knownIssue, params object[] args)
        {
            var expectation = UnitSpecs.Name(spec, row);
            var data = new TestCaseData(args).SetName(Clean($"{expectation} {what}"))
                .SetProperty("Id", id).SetProperty("Expectation", expectation).SetCategory("Edit");
            if (!string.IsNullOrEmpty(knownIssue)) data = data.SetProperty(KnownIssueProperty, knownIssue);
            return data;
        }

        /// A negative control (RULES R8.2): a planted expectation that must make the case fail.
        public static TestCaseData Control(string id, string planted, params object[] args) =>
            new TestCaseData(args).SetName(Clean($"control {planted}"))
                .SetProperty("Id", id).SetProperty("Expectation", "planted: " + planted).SetCategory("Edit").SetCategory("QA.Control");

        /// An expectation the template can't run without changing the game (RULES R16.3): ignored, with its reason
        /// and its testability finding id, so the report lists it instead of hiding it.
        public static TestCaseData NotRunnable(string id, string spec, string row, string what, string testability, string reason, params object[] args) =>
            Case(id, spec, row, what, null, args).SetProperty(TestabilityProperty, testability).Ignore($"not runnable as a unit test ({testability}): {reason}");

        // NUnit shows the name as-is; parentheses and commas would read as arguments
        static string Clean(string s) => s.Replace('(', '[').Replace(')', ']').Replace(',', ';').Replace('"', '\'');

        /// One R7.8 line per failing check; the case fails with all of them, so one run shows every disagreement.
        public static void Judge(string what, List<string> failures, List<string> notes)
        {
            foreach (var n in notes) Debug.Log($"[QA][unit] {what}: {n}");
            if (failures.Count == 0) { Debug.Log($"[QA][unit] {what}: PASS"); return; }
            foreach (var f in failures) Debug.Log($"[QA][unit] {what}: FAIL {f}");
            Assert.Fail(string.Join(" | ", failures));
        }
    }

    public enum PrefKind { Int, Float, String }
    public struct PrefKey
    {
        public string Name; public PrefKind Kind;
        public PrefKey(string name, PrefKind kind) { Name = name; Kind = kind; }
    }

    /// PlayerPrefs in the Editor are this PC's registry (KB section 16a): every key a game function may write is
    /// snapshot first and written back afterwards (an absent key is deleted again). The values are never logged (R11).
    public sealed class PrefsGuard : IDisposable
    {
        readonly List<(PrefKey key, bool had, object value)> _saved = new List<(PrefKey, bool, object)>();

        public PrefsGuard(IEnumerable<PrefKey> keys)
        {
            foreach (var k in keys.GroupBy(k => k.Name).Select(g => g.First()))
            {
                var had = PlayerPrefs.HasKey(k.Name);
                object v = !had ? null : k.Kind == PrefKind.Int ? (object)PlayerPrefs.GetInt(k.Name) : k.Kind == PrefKind.Float ? PlayerPrefs.GetFloat(k.Name) : PlayerPrefs.GetString(k.Name);
                _saved.Add((k, had, v));
            }
        }

        public void Dispose()
        {
            foreach (var (k, had, v) in _saved)
            {
                if (!had) { PlayerPrefs.DeleteKey(k.Name); continue; }
                switch (k.Kind)
                {
                    case PrefKind.Int: PlayerPrefs.SetInt(k.Name, (int)v); break;
                    case PrefKind.Float: PlayerPrefs.SetFloat(k.Name, (float)v); break;
                    default: PlayerPrefs.SetString(k.Name, (string)v); break;
                }
            }
            PlayerPrefs.Save();
        }
    }

    /// Shape-based access to a private game member (RULES R5.3, R16.3): selected by type and signature only, never by
    /// name, and exactly one match or the test fails loudly. Editor-only; every use is listed in D-055.
    public static class ShapeHook
    {
        const BindingFlags Inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags Stat = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        static T One<T>(IEnumerable<T> found, string shape)
        {
            var list = found.ToList();
            if (list.Count != 1) throw new AssertionException($"testability: shape '{shape}' matched {list.Count} member(s), expected exactly 1 (RULES R5.3, D-055): the game changed, update the hook");
            return list[0];
        }

        /// The single instance field of the given type.
        public static void SetField(object target, Type fieldType, object value) =>
            One(target.GetType().GetFields(Inst).Where(f => f.FieldType == fieldType), $"{target.GetType().Name} field of type {fieldType.Name}").SetValue(target, value);

        /// The single instance property of the given type, through its (private) setter.
        public static void SetProperty(object target, Type propertyType, object value) =>
            One(target.GetType().GetProperties(Inst).Where(p => p.PropertyType == propertyType && p.GetSetMethod(true) != null), $"{target.GetType().Name} settable property of type {propertyType.Name}")
                .GetSetMethod(true).Invoke(target, new[] { value });

        /// The single static property of the given type on a type (e.g. a singleton's Instance), through its setter.
        public static void SetStatic(Type owner, Type propertyType, object value) =>
            One(owner.GetProperties(Stat).Where(p => p.PropertyType == propertyType && p.GetSetMethod(true) != null), $"{owner.Name} static property of type {propertyType.Name}")
                .GetSetMethod(true).Invoke(null, new[] { value });

        public static object GetStatic(Type owner, Type propertyType) =>
            One(owner.GetProperties(Stat).Where(p => p.PropertyType == propertyType), $"{owner.Name} static property of type {propertyType.Name}").GetValue(null);

        /// The single non-public instance method with this signature.
        public static MethodInfo Method(Type owner, Type returnType, params Type[] parameters) =>
            Method(owner, returnType.FullName, parameters);

        /// The same, with the return type given by its full name (a third-party type this assembly doesn't reference).
        public static MethodInfo Method(Type owner, string returnTypeFullName, params Type[] parameters) =>
            One(owner.GetMethods(Inst).Where(m => !m.IsPublic && m.ReturnType.FullName == returnTypeFullName && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(parameters)),
                $"{owner.Name} non-public method ({string.Join(", ", parameters.Select(p => p.Name))}) -> {returnTypeFullName}");
    }
}
#endif
