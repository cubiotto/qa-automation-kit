using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace QA.Automation
{
    /// One analytics event as the game sent it (SIGNATURE_INDEX section 3). Params hold the values converted the way
    /// the game's Firebase agent converts them (KB section 11.2): integral -> long, float/double -> double, else string.
    public sealed class CapturedEvent
    {
        public int Seq;
        public float T;                 // Time.realtimeSinceStartup
        public string Layer = "L1";     // L1 in-process recorder (KB section 11.3)
        public string Agent;            // "firebase-path" (non-UA recorder) or "ua" (UA recorder)
        public string Name;
        public Dictionary<string, object> Params = new Dictionary<string, object>();
        public string TestId;
        public int Step;
        public string Screen;

        public string ParamsText() =>
            Params == null || Params.Count == 0 ? "{}" :
            "{" + string.Join(", ", Params.Select(p => p.Key + "=" + FormatValue(p.Value))) + "}";

        static string FormatValue(object v) =>
            v == null ? "null" : v is string s ? "\"" + s + "\"" : Convert.ToString(v, CultureInfo.InvariantCulture);
    }

    /// One ad lifecycle event from the ad seam or the Athena ad events (SIGNATURE_INDEX section 3).
    public sealed class AdEvent
    {
        public int Seq;
        public float T;
        public string Kind;             // e.g. interstitial.show, rewarded.earned, banner.refresh
        public string Format;           // interstitial | rewarded | banner
        public string Placement;
        public string AdUnit;
        public string Network;
        public int Level;
        public override string ToString() => $"{Kind} placement={Placement ?? "-"} network={Network ?? "-"} level={Level}";
    }

    public interface IEventSink { void Add(CapturedEvent e); }
    public interface IAdEventSink { void Add(AdEvent e); }

    /// Ring buffer of captured events. Mark() / Since(mark) let a test look only at what happened during its steps.
    public sealed class EventProbe : IEventSink
    {
        public const int Capacity = 2000;
        readonly List<CapturedEvent> _events = new List<CapturedEvent>();
        readonly object _lock = new object();
        int _seq;

        public bool LogEachEvent = true;
        public int Count { get { lock (_lock) return _seq; } }

        public void Add(CapturedEvent e)
        {
            lock (_lock)
            {
                e.Seq = ++_seq;
                _events.Add(e);
                if (_events.Count > Capacity) _events.RemoveAt(0);
            }
            if (LogEachEvent) QALog.Info("events", $"#{e.Seq} [{e.Agent}] {e.Name} {e.ParamsText()}");
        }

        public int Mark() { lock (_lock) return _seq; }

        public IReadOnlyList<CapturedEvent> Since(int mark)
        {
            lock (_lock) return _events.Where(x => x.Seq > mark).ToList();
        }

        public IReadOnlyList<CapturedEvent> Last(int n)
        {
            lock (_lock) return _events.Skip(Math.Max(0, _events.Count - n)).ToList();
        }
    }

    public sealed class AdProbe : IAdEventSink
    {
        public const int Capacity = 500;
        readonly List<AdEvent> _events = new List<AdEvent>();
        readonly object _lock = new object();
        int _seq;

        public int Count { get { lock (_lock) return _seq; } }

        public void Add(AdEvent e)
        {
            lock (_lock)
            {
                e.Seq = ++_seq;
                _events.Add(e);
                if (_events.Count > Capacity) _events.RemoveAt(0);
            }
            QALog.Info("ads", $"#{e.Seq} {e}");
        }

        public int Mark() { lock (_lock) return _seq; }
        public IReadOnlyList<AdEvent> Since(int mark) { lock (_lock) return _events.Where(x => x.Seq > mark).ToList(); }
        public IReadOnlyList<AdEvent> Last(int n) { lock (_lock) return _events.Skip(Math.Max(0, _events.Count - n)).ToList(); }
    }

    /// Process-wide probes. Adapters install taps that feed them; tests and the panel read them.
    public static class QAProbes
    {
        public static readonly EventProbe Events = new EventProbe();
        public static readonly AdProbe Ads = new AdProbe();

        /// Converts a parameter value the way the game's FirebaseAnalyticsAgent does (KB section 11.2).
        public static object ToFirebaseValue(object value)
        {
            switch (value)
            {
                case sbyte _: case byte _: case short _: case ushort _: case int _: case uint _: case long _: case ulong _:
                    return Convert.ToInt64(value, CultureInfo.InvariantCulture);
                case float _: case double _:
                    return Convert.ToDouble(value, CultureInfo.InvariantCulture);
                default:
                    var s = value == null ? string.Empty : value.ToString();
                    return s.Length > 100 ? s.Substring(0, 100) : s;
            }
        }

        public static string Summary()
        {
            var sb = new StringBuilder();
            sb.Append($"events={Events.Count} ads={Ads.Count}");
            return sb.ToString();
        }
    }
}
