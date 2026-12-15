#if QA_AUTOMATION
using System;
using System.Linq;
using System.Reflection;
using UnityEditor;

namespace QA.Automation.UnitTests
{
    /// Kit 0.2.0 (SIGNATURE_INDEX section 24): the kit finds the game's own implementation of an interface (scanner
    /// bindings, unit bindings, unlock probe) instead of naming the game's class. The Editor knows every compiled type
    /// (TypeCache), so no list is kept by hand. A game's implementation must be public and live outside the kit's own
    /// assemblies (QA.Automation.*); the kit's test doubles are internal, so they are never picked.
    /// Debug path: every pick is logged "[QA][bindings] <what>: <type> (<assembly>)"; none or several is an error in words.
    public static class GameBindingFinder
    {
        public static T Find<T>(string what, string where) where T : class
        {
            var found = TypeCache.GetTypesDerivedFrom<T>()
                .Where(t => !t.IsAbstract && !t.IsInterface && !t.ContainsGenericParameters && t.IsVisible)
                .Where(t => !t.Assembly.GetName().Name.StartsWith("QA.Automation.", StringComparison.Ordinal))
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .ToList();
            if (found.Count == 0)
                throw new InvalidOperationException($"[QA][bindings] this game has no {what} yet: write one public class that implements {typeof(T).Name} in {where} (the qa-onboard skill has a template).");
            if (found.Count > 1)
                throw new InvalidOperationException($"[QA][bindings] this game has {found.Count} {what}: {string.Join(", ", found.Select(t => t.FullName))}. Keep one.");
            var type = found[0];
            UnityEngine.Debug.Log($"[QA][bindings] {what}: {type.FullName} ({type.Assembly.GetName().Name})");
            // a static Instance (the game's own singleton) wins, else a new object
            var instance = type.GetField("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
                           ?? type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            return instance as T ?? (T)Activator.CreateInstance(type, true);
        }
    }
}

namespace QA.Automation.UnitTests.Scanner
{
    /// The game's Code Scanner bindings (was `new DinoDokuScanBindings()` in CodeScanner, kit 0.1.0).
    public static class ActiveScanBindings
    {
        static IScanBindings s_current;
        public static IScanBindings Current => s_current ??= GameBindingFinder.Find<IScanBindings>("scanner bindings", "Assets/_Automation/<Game>/UnitTests/Editor/Scanner");
    }
}

namespace QA.Automation.UnitTests.DataDriven
{
    /// The game's bindings for the data-driven templates (kit 0.1.0 had each game define this class itself).
    public static class ActiveUnitBindings
    {
        static IUnitBindings s_current;
        public static IUnitBindings Current => s_current ??= GameBindingFinder.Find<IUnitBindings>("unit-test bindings", "Assets/_Automation/<Game>/UnitTests/Editor/DataDriven");
    }
}
#endif
