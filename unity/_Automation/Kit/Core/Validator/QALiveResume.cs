using System;
using System.IO;
using System.Linq;
using QA.Automation.Suites.Resume;
using UnityEngine;

namespace QA.Automation
{
    // WP-AUTO step 4b-d (SIGNATURE_INDEX section 21): Saved progress while you play, a Live Check topic. A level the
    // tester leaves mid-way (Back to Home, or the app sent to the background) is compared when it is back: the level,
    // the hearts, the fossils found, every cell as drawn, and no game_start (the 3e rule, judged by ResumeRun.Problems).
    // A level that ended (win or lose popup) or another level started is not compared. Written once in Core: only
    // ILevelPlay (the screens, LevelReady, Picture) and the event probe.

    internal static class QALiveResume
    {
        const string Module = "val";
        /// How long the level must take input after coming back before its picture is read (the board settles).
        public const float SettleSec = 1.5f, PictureEverySec = 0.5f;

        static ValSessionData s_session;
        static LevelPicture s_last;           // the newest picture while the level was on screen
        static LevelPicture s_before;         // the picture when the level was left (null = not waiting)
        static string s_how;
        static double s_leftAt;
        static int s_mark;
        static float s_nextPicture, s_backSince = -1f;
        static bool s_subscribed;

        internal static bool On => s_session != null;

        internal static void Begin(ValSessionData session)
        {
            s_session = session; s_last = null; s_before = null; s_backSince = -1f;
            QAAppState.Ensure();
            if (!s_subscribed) { s_subscribed = true; QAAppState.Changed += OnPause; }
            QALog.Info(Module, "Saved progress is watched: a level left mid-way is compared when it is back");
        }

        internal static void End() { s_session = null; s_last = null; s_before = null; }

        /// The app is going to the background: the picture is taken now, before the app freezes.
        static void OnPause(bool paused)
        {
            if (!paused || s_session == null || s_before != null) return;
            var play = QAGame.Play;
            if (play == null || QAScreens.Current() != play.GameplayScreen || !play.LevelReady) return;
            Left(play.Picture(), "app");
        }

        static void Left(LevelPicture before, string how)
        {
            s_before = before; s_how = how; s_leftAt = QAValidator.Now; s_mark = QAProbes.Events.Mark(); s_backSince = -1f;
            QALog.Info(Module, $"level {before.level} left mid-way ({(how == "app" ? "the app went to the background" : "Back to Home")}): {before}");
        }

        /// Called with every Live Check poll; true when a row was added.
        internal static bool Poll(double now)
        {
            var play = QAGame.Play;
            if (s_session == null || play == null) return false;
            var screen = QAScreens.Current();
            var onLevel = screen == play.GameplayScreen && play.LevelReady;

            if (s_before == null)
            {
                if (onLevel)
                {
                    if (Time.realtimeSinceStartup >= s_nextPicture) { s_last = play.Picture(); s_nextPicture = Time.realtimeSinceStartup + PictureEverySec; }
                    return false;
                }
                if (screen == play.WinScreen || (play.LoseScreen != null && screen == play.LoseScreen)) { s_last = null; return false; }   // the level ended
                if (screen == play.HomeScreen && s_last != null && s_last.board != null) Left(s_last, "home");
                return false;
            }

            // waiting for the level to come back
            if (!onLevel) { s_backSince = -1f; return false; }
            if (play.Level != s_before.level)
            {
                QALog.Info(Module, $"level {play.Level} started, not level {s_before.level}: the level left is not compared");
                s_before = null; s_last = null; return false;
            }
            if (s_backSince < 0f) { s_backSince = Time.realtimeSinceStartup; return false; }
            if (Time.realtimeSinceStartup - s_backSince < SettleSec) return false;

            var r = new ResumeRecord { how = s_how == "app" ? "app" : "home", before = s_before, after = play.Picture() };
            r.gameStarts = QAProbes.Events.Since(s_mark).Count(e => e.Name == ResumeRun.StartEvent && !e.Params.ContainsKey(QAValidator.PlantedParam));
            var row = Judge(r, s_session.resume.Count + 1, now, Math.Round(now - s_leftAt, 1));
            s_session.resume.Add(row);
            QALog.Info(Module, $"Saved progress #{row.id} {row.verdict}: {row.says}");
            if (row.verdict == "FAIL")
            {
                QAValidator.MarkFail();
                var name = $"VAL_resume{row.id}.png";
                row.screenshot = "screenshots/" + name;
                QACapture.Request(Path.Combine(s_session.runFolder, "screenshots", name), ok => { if (!ok) row.screenshot = null; });
            }
            s_before = null; s_last = r.after;
            return true;
        }

        /// The verdict of one leave and come back (pure: SELF-VAL-0xx drives it).
        internal static ValResumeRow Judge(ResumeRecord r, int id, double t, double away, bool planted = false)
        {
            if (planted) { r.planted = true; r.plantedWhat = "hearts"; }
            var problems = ResumeRun.Problems(r);
            return new ValResumeRow { id = id, t = t, away = away, how = r.how, before = r.before, after = r.after, gameStarts = r.gameStarts, planted = planted,
                                      verdict = problems.Count == 0 ? "PASS" : "FAIL", says = ResumeRun.Says(r) };
        }

        internal static (int pass, int fail) Counts(ValSessionData s) =>
            s == null ? (0, 0) : (s.resume.Count(x => !x.planted && x.verdict == "PASS"), s.resume.Count(x => !x.planted && x.verdict == "FAIL"));
    }
}
