using System;
using System.Collections;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace QA.Automation
{
    /// Who does a test's step outside the app (D-074): the PC from the QA Tool (T3), a person in Assisted mode (T2), or
    /// nobody (the test is Skipped with the reason).
    public enum Helper { None, Pc, Person }

    /// The app's own pause and resume, as Android reports them (Unity's OnApplicationPause on a QA object, on the runner's
    /// GameObject). It only records: nothing of the game is read or written, so the idle footprint is unchanged (R0.8-3).
    public sealed class QAAppState : MonoBehaviour
    {
        public static int PauseCount { get; private set; }
        public static int ResumeCount { get; private set; }
        /// Time.realtimeSinceStartup of the last pause and resume (-1: none yet); the wall clock for the time away.
        public static float LastPausedAt { get; private set; } = -1f;
        public static float LastResumedAt { get; private set; } = -1f;
        public static bool Paused { get; private set; }
        static DateTime s_pausedUtc;
        public static double LastAwaySec { get; private set; }
        /// Step 4b-d: told at the pause (true, before the app freezes) and at the resume (false); a Live Check's Saved progress
        /// watch takes its picture at the pause.
        public static event Action<bool> Changed;

        public static void Ensure()
        {
            var runner = QARunner.Ensure();
            if (runner.GetComponent<QAAppState>() == null) runner.gameObject.AddComponent<QAAppState>();
        }

        void OnApplicationPause(bool paused) => Note(paused);

        static void Note(bool paused)
        {
            if (paused == Paused) return;
            Paused = paused;
            if (paused) { PauseCount++; LastPausedAt = Time.realtimeSinceStartup; s_pausedUtc = DateTime.UtcNow; QALog.Info(QAOutside.Module, $"the app went to the background (pause #{PauseCount})"); }
            else { ResumeCount++; LastResumedAt = Time.realtimeSinceStartup; LastAwaySec = (DateTime.UtcNow - s_pausedUtc).TotalSeconds; QALog.Info(QAOutside.Module, $"the app is back in front after {QALog.Num(LastAwaySec, "0.0")} s (resume #{ResumeCount})"); }
            try { Changed?.Invoke(paused); } catch (Exception e) { QALog.Warn(QAOutside.Module, "pause listener failed: " + e.Message); }
        }
    }

    /// What a leave-and-come-back did: when the app paused and resumed (realtime, for the test cases' step times).
    public sealed class LeaveResult { public float pausedAt, resumedAt; public double awaySec; public string helper; }

    /// The steps outside the app (D-074), done for real: leaving it (the Home key, then opening it again) and closing it
    /// (Home, close, open). The PC does them from the QA Tool through two files in QAAutomation/pc/ (the phone writes
    /// request.json, the PC writes done.json); a person does them after a prompt in Assisted mode.
    public static class QAOutside
    {
        public const string Module = "outside";
        public static string Folder => Path.Combine(RunJournal.Folder, "pc");
        public static string RequestPath => Path.Combine(Folder, "request.json");
        public static string DonePath => Path.Combine(Folder, "done.json");
        /// The QA Tool checks for a request about every 2 s; it answers within this time or the step fails.
        public const float PcAnswerSec = 30f;
        /// A person gets this long to come back after the prompt.
        public const float PersonSec = 120f;
        /// How long the app stays away when the PC leaves it.
        public static float AwaySec => QARunSettings.AwaySec;   // Test settings (D-076), 5 s by default
        const string StateKey = "outside.helper";

        public sealed class Request { public string id, action, test; public double seconds; public string utc; }
        public sealed class Done { public string id, action, did, why; public bool ok; public string utc; }

        public static Helper Who(QAContext ctx) => ctx.Run.pcHelper ? Helper.Pc : ctx.Mode == RunMode.Assisted ? Helper.Person : Helper.None;

        /// Why a step can't be done now, in plain words (the test is Skipped with it).
        public static string NobodyWhy(string what) =>
            $"{what} needs someone outside the app: run it from the QA Tool on the PC, or from the Cheat Panel in Assisted mode with a person at the phone";

        static Helper Require(QAContext ctx, string what)
        {
            var who = Who(ctx);
            if (who == Helper.None) throw new QASkipException(NobodyWhy(what));
            if (Application.isEditor) throw new QASkipException($"{what} is done on the phone (the Editor has no Home key)");
            ctx.Record.tier = who == Helper.Pc ? "T3" : "T2";
            return who;
        }

        /// Leaves the app for real and comes back (S2's app.unfocus + app.focus). The app is frozen while it is away, so
        /// both happen in one go: the PC presses Home, waits, opens the game again; or a person does it after a prompt.
        public static IEnumerator LeaveAndComeBack(QAContext ctx, Action<LeaveResult> done, float awaySec = -1f)
        {
            if (awaySec <= 0f) awaySec = AwaySec;
            var who = Require(ctx, "Leaving the app");
            QAAppState.Ensure();
            int pauses = QAAppState.PauseCount, resumes = QAAppState.ResumeCount;
            string helper;
            if (who == Helper.Pc)
            {
                var id = Ask(ctx, "leave", awaySec);
                ctx.Step($"the PC presses the phone's Home key, then opens the game again after {QALog.Num(awaySec, "0")} s");
                yield return WaitOrRefused(ctx, id, "the app went to the background and came back", () => QAAppState.PauseCount > pauses && QAAppState.ResumeCount > resumes, PcAnswerSec + awaySec + 15f);
                var answer = default(Done);
                yield return ctx.WaitUntil("the PC's answer", () => (answer = Answer(id)) != null, 10f);
                helper = $"the PC pressed the Home key and opened the game again ({answer.did ?? "done"})";
            }
            else
            {
                yield return ctx.Assist($"When you tap Done, the game goes to the phone's Home screen. Wait about 5 seconds, then open {Application.productName} again from its icon.", PersonSec);
                ctx.Step("the game goes to the phone's Home screen; a person opens it again");
                if (!MoveToBack()) throw new InvalidOperationException("the game could not go to the phone's Home screen (moveTaskToBack refused)");
                yield return ctx.WaitUntil("the person opened the game again", () => QAAppState.PauseCount > pauses && QAAppState.ResumeCount > resumes, PersonSec);
                helper = "a person opened the game again from its icon";
            }
            ctx.Record.helper = helper;
            QALog.Info(Module, $"{ctx.TestId}: left the app for {QALog.Num(QAAppState.LastAwaySec, "0.0")} s; {helper}");
            done?.Invoke(new LeaveResult { pausedAt = QAAppState.LastPausedAt, resumedAt = QAAppState.LastResumedAt, awaySec = QAAppState.LastAwaySec, helper = helper });
        }

        /// Closes the game and opens it again (Home, close, open: what a player does). The process ends here: the test must
        /// declare Relaunches and continue when ctx.ResumedFromKill (AfterRelaunch tells who did it).
        public static IEnumerator CloseAndReopen(QAContext ctx, float closedSec = 0f)
        {
            var who = Require(ctx, "Closing the game");
            ctx.SaveState(StateKey, who == Helper.Pc ? "pc" : "person");
            if (who == Helper.Pc)
            {
                var id = Ask(ctx, "relaunch", closedSec);   // step 4b-c: how long the game stays closed (the PC's default when 0)
                ctx.SaveState(StateKey + ".id", id);
                ctx.Step("the PC presses Home, closes the game and opens it again");
                yield return WaitOrRefused(ctx, id, "the game to be closed by the PC", () => false, PcAnswerSec + 30f);
            }
            else
            {
                yield return ctx.Assist($"When you tap Done, close {Application.productName} (the phone's Home key, then swipe it away in the recent apps) and open it again.", PersonSec);
                ctx.Step("a person closes the game and opens it again");
                yield return ctx.WaitUntil("the person closed the game", () => false, PersonSec + 60f);
            }
        }

        /// After the relaunch: the record's tier and who did it (the PC's answer when it was the PC).
        public static void AfterRelaunch(QAContext ctx)
        {
            var who = ctx.LoadState(StateKey);
            ctx.Record.tier = who == "pc" ? "T3" : who == "person" ? "T2" : ctx.Record.tier;
            var answer = who == "pc" ? Answer(ctx.LoadState(StateKey + ".id")) : null;
            ctx.Record.helper = who == "pc" ? $"the PC closed the game and opened it again ({answer?.did ?? "no answer file"})" : who == "person" ? "a person closed the game and opened it again" : "the game was relaunched";
            QALog.Info(Module, $"{ctx.TestId}: back after the relaunch; {ctx.Record.helper}");
        }

        static string Ask(QAContext ctx, string action, double seconds)
        {
            Directory.CreateDirectory(Folder);
            try { if (File.Exists(DonePath)) File.Delete(DonePath); } catch (Exception e) { QALog.Warn(Module, "old answer not removed: " + e.Message); }
            var r = new Request { id = Guid.NewGuid().ToString("N").Substring(0, 12), action = action, test = ctx.TestId, seconds = seconds, utc = DateTime.UtcNow.ToString("o") };
            var tmp = RequestPath + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(r));
            if (File.Exists(RequestPath)) File.Delete(RequestPath);
            File.Move(tmp, RequestPath);
            QALog.Info(Module, $"{ctx.TestId}: asked the PC to {action}{(seconds > 0 ? $" ({QALog.Num(seconds, "0")} s away)" : "")} (request {r.id})");
            return r.id;
        }

        /// Waits for the condition; the PC's answer "not done" (e.g. an ad has focus) fails the step with its reason.
        static IEnumerator WaitOrRefused(QAContext ctx, string id, string what, Func<bool> condition, float seconds)
        {
            yield return ctx.WaitUntil(what, () =>
            {
                var a = Answer(id);
                if (a != null && !a.ok) throw new InvalidOperationException($"the PC did not {a.action}: {a.why}");
                return condition();
            }, seconds);
        }

        static Done Answer(string id)
        {
            try
            {
                if (id == null || !File.Exists(DonePath)) return null;
                var d = JsonConvert.DeserializeObject<Done>(File.ReadAllText(DonePath));
                return d != null && d.id == id ? d : null;
            }
            catch (Exception) { return null; }                         // being written: read it again next frame
        }

        /// The game's task goes behind the phone's Home screen (Android Activity.moveTaskToBack), as when a player presses
        /// Home. Plain JNI, no manifest change.
        static bool MoveToBack()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try { return UnityEngine.Android.AndroidApplication.currentActivity.Call<bool>("moveTaskToBack", true); }
            catch (Exception e) { QALog.Warn(Module, "moveTaskToBack failed: " + e.Message); return false; }
#else
            return false;
#endif
        }
    }
}
