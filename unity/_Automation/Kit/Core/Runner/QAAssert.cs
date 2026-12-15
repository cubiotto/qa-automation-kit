using System;
using System.Collections.Generic;
using System.Globalization;

namespace QA.Automation
{
    /// Assertions. Every failure message has the RULES R7.8 form: "<what>: expected <X> (source: <spec ref>) but was <Y>".
    public sealed class QAAssert
    {
        public int Count { get; private set; }

        public void Equal<T>(T expected, T actual, string what, string source)
        {
            Count++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new QAAssertionException(what, Show(expected), Show(actual), source);
            QALog.Info("assert", $"ok {what} == {Show(actual)}");
        }

        public void True(bool condition, string what, string source)
        {
            Count++;
            if (!condition) throw new QAAssertionException(what, "true", "false", source);
            QALog.Info("assert", $"ok {what}");
        }

        public void InRange(double min, double max, double actual, string what, string source)
        {
            Count++;
            if (double.IsNaN(actual) || actual < min || actual > max)
                throw new QAAssertionException(what, $"{QALog.Num(min, "0.###")}..{QALog.Num(max, "0.###")}", QALog.Num(actual, "0.###"), source);
            QALog.Info("assert", $"ok {what} = {QALog.Num(actual, "0.###")} in {QALog.Num(min, "0.###")}..{QALog.Num(max, "0.###")}");
        }

        public void Fail(string what, string source)
        {
            Count++;
            throw new QAAssertionException(what, "(explicit failure)", "(failed)", source);
        }

        public static string Show(object v)
        {
            switch (v)
            {
                case null: return "null";
                case string s: return "\"" + s + "\"";
                case IFormattable f: return f.ToString(null, CultureInfo.InvariantCulture);
                default: return v.ToString();
            }
        }
    }

    public sealed class QAAssertionException : Exception
    {
        public QAAssertionException(string what, string expected, string actual, string source)
            : base($"{what}: expected {expected} (source: {source ?? "unspecified"}) but was {actual}")
        { What = what; Expected = expected; Actual = actual; Source = source; }

        /// A failure that is only a proven bug (RULES R2.2): the runner reports the test KNOWN with this finding id.
        public QAAssertionException(string what, string expected, string actual, string source, string knownFinding)
            : this(what, expected, actual, source) { Finding = knownFinding; }

        /// The proven finding this failure is (e.g. "F-026"), or null for a new failure.
        public string Finding { get; }
        public string What { get; }
        public string Expected { get; }
        public string Actual { get; }
        public string Source { get; }
    }
}
