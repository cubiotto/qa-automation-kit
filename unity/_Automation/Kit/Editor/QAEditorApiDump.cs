using System;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace QA.Automation.Editor
{
    /// Debug path for spike S9: dumps the Build Profile API of the running editor, so internal
    /// signatures can be checked after a Unity upgrade. Read-only.
    public static class QAEditorApiDump
    {
        const string Tag = "[QA][build]";

        [MenuItem("QA Automation/Debug/Dump Build Profile API")]
        public static void Dump()
        {
            var sb = new StringBuilder();
            var types = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => a.GetName().Name.StartsWith("UnityEditor"))
                .SelectMany(SafeTypes)
                .Where(t => t.Namespace != null && t.Namespace.StartsWith("UnityEditor.Build.Profile"))
                .OrderBy(t => t.FullName);
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                     BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var t in types)
            {
                sb.AppendLine($"{Tag} TYPE {t.FullName} ({t.Assembly.GetName().Name})");
                foreach (var m in t.GetMembers(all).OrderBy(m => m.Name))
                {
                    if (m is MethodInfo mi && mi.IsSpecialName) continue;
                    sb.AppendLine($"{Tag}   {m.MemberType} {Describe(m)}");
                }
            }
            Debug.Log(sb.ToString());
        }

        static Type[] SafeTypes(Assembly a)
        {
            try { return a.GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null).ToArray(); }
        }

        static string Describe(MemberInfo m)
        {
            switch (m)
            {
                case MethodInfo mi:
                    return $"{(mi.IsStatic ? "static " : "")}{mi.ReturnType.Name} {mi.Name}(" +
                           string.Join(", ", mi.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name)) + ")";
                case ConstructorInfo ci:
                    return ".ctor(" + string.Join(", ", ci.GetParameters().Select(p => p.ParameterType.Name)) + ")";
                case PropertyInfo pi:
                    return $"{pi.PropertyType.Name} {pi.Name} {{{(pi.GetMethod != null ? "get;" : "")}{(pi.SetMethod != null ? "set;" : "")}}}";
                case FieldInfo fi:
                    return $"{(fi.IsStatic ? "static " : "")}{fi.FieldType.Name} {fi.Name}";
                default:
                    return m.Name;
            }
        }
    }
}
