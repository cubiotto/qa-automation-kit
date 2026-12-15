using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QA.Automation
{
    /// Drives an IEnumerator tree by hand, one frame per Tick (SIGNATURE_INDEX section 2). Unlike StartCoroutine,
    /// an exception anywhere in a nested step is captured and stops the test instead of being swallowed.
    /// Supported yields: an IEnumerator (runs nested), null or any value (next frame), CustomYieldInstruction
    /// (e.g. WaitForSecondsRealtime). Unity YieldInstructions (WaitForSeconds, WaitForEndOfFrame) are rejected:
    /// they only work under StartCoroutine and would use scaled time (RULES R7.5).
    public sealed class QAScheduler
    {
        readonly Stack<IEnumerator> _stack = new Stack<IEnumerator>();
        CustomYieldInstruction _custom;

        public QAScheduler(IEnumerator root) { _stack.Push(root ?? throw new ArgumentNullException(nameof(root))); }

        public Exception Error { get; private set; }
        public bool Finished { get; private set; }

        /// Advances one frame. Returns true while the tree is still running.
        public bool Tick()
        {
            if (Finished) return false;
            if (_custom != null)
            {
                if (_custom.keepWaiting) return true;
                _custom = null;
            }
            int guard = 0;
            while (_stack.Count > 0)
            {
                if (++guard > 10000) { return Stop(new InvalidOperationException("more than 10000 nested steps in one frame (runaway loop?)")); }
                var top = _stack.Peek();
                bool moved;
                try { moved = top.MoveNext(); }
                catch (Exception e) { return Stop(e); }
                if (!moved) { _stack.Pop(); continue; }                     // the parent continues in the same frame
                var current = top.Current;
                if (current is IEnumerator nested) { _stack.Push(nested); continue; }
                if (current is CustomYieldInstruction custom) { _custom = custom; return true; }
                if (current is YieldInstruction yi)
                    return Stop(new NotSupportedException($"{yi.GetType().Name} is not supported in QA tests: use QAWait.Seconds / ctx.Idle (unscaled time)"));
                return true;                                                   // null or a value: next frame
            }
            Finished = true;
            return false;
        }

        bool Stop(Exception e)
        {
            Error = e;
            Finished = true;
            while (_stack.Count > 0) { try { (_stack.Pop() as IDisposable)?.Dispose(); } catch { } }   // runs finally blocks
            return false;
        }

        /// Runs body with a deadline in unscaled seconds; throws QATimeoutException when it expires.
        public static IEnumerator WithTimeout(IEnumerator body, float seconds, string what)
        {
            var inner = new QAScheduler(body);
            var deadline = Time.realtimeSinceStartup + seconds;
            while (inner.Tick())
            {
                if (Time.realtimeSinceStartup > deadline)
                {
                    inner.Stop(new QATimeoutException(what, seconds));
                    throw new QATimeoutException(what, seconds);
                }
                yield return null;
            }
            if (inner.Error != null) throw new QANestedException(inner.Error);
        }
    }

    /// Unscaled waits for tests (RULES R7.3: prefer ctx.WaitUntil; a fixed wait only for a spec'd duration).
    public static class QAWait
    {
        public static IEnumerator Seconds(float seconds)
        {
            var end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end) yield return null;
        }

        public static IEnumerator Frames(int frames)
        {
            for (int i = 0; i < frames; i++) yield return null;
        }
    }

    public class QATimeoutException : Exception
    {
        public QATimeoutException(string what, float seconds) : base($"timeout after {QALog.Num(seconds, "0.#")} s waiting for: {what}") { What = what; Seconds = seconds; }
        public string What { get; }
        public float Seconds { get; }
    }

    /// Wraps an exception raised inside a nested scheduler, keeping the original as InnerException.
    public sealed class QANestedException : Exception
    {
        public QANestedException(Exception inner) : base(inner.Message, inner) { }
    }

    /// Thrown to end a test as SKIPPED (e.g. a T2 step in unattended mode).
    public sealed class QASkipException : Exception { public QASkipException(string why) : base(why) { } }

    /// Thrown when a T2 assist prompt isn't answered in time.
    public sealed class QAAssistTimeoutException : Exception { public QAAssistTimeoutException(string what) : base(what) { } }
}
