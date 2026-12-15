using UnityEngine;
using UnityEngine.UI;

namespace QA.Automation
{
    /// Run HUD (WP-05): a slim bar shown during every run, however it was started. It never blocks the game: only
    /// its two buttons take taps (the board reads Physics2D, not uGUI, KB section 4). Stop needs two taps within
    /// 3 s. Move flips the bar between the top and the bottom of the screen. Hidden while a screenshot is taken.
    public static class QAHud
    {
        const string Module = "hud";
        static GameObject s_root;
        static Canvas s_canvas;
        static CanvasGroup s_group;
        static RectTransform s_bar;
        static Text s_text;
        static Button s_stop;
        static float s_stopArmedUntil = -1;
        static bool s_bottom;

        /// True when the bar is on screen (a run is active and no capture is in progress).
        public static bool Visible => s_canvas != null && s_canvas.enabled;   // also true while hidden for a capture
        /// The text the bar shows now (for SELF-HUD-001 and logs).
        public static string Text => s_text != null ? s_text.text : "";

        public static void Show()
        {
            if (s_root == null) Build();
            Tick();
        }

        static void Build()
        {
            var safe = QAUi.Canvas("QA.Automation.Hud", QAUi.OrderHud, out s_root);
            s_canvas = s_root.GetComponent<Canvas>();
            s_group = s_root.AddComponent<CanvasGroup>();
            s_bar = QAUi.Child(safe, "Bar");
            Place();
            QAUi.Panel(s_bar, new Color(0f, 0f, 0f, 0.72f), false);

            var text = QAUi.Child(s_bar, "Text"); QAUi.Stretch(text, 18, 380, 6, 6);
            s_text = QAUi.Label(text, "", 27, TextAnchor.MiddleLeft);

            var move = QAUi.Child(s_bar, "Move");
            move.anchorMin = new Vector2(1, 0); move.anchorMax = new Vector2(1, 1); move.pivot = new Vector2(1, 0.5f);
            move.offsetMin = new Vector2(-370, 12); move.offsetMax = new Vector2(-230, -12);
            QAUi.Button(move, "Move", QAUi.Muted, () => { s_bottom = !s_bottom; Place(); QALog.Info(Module, "moved to the " + (s_bottom ? "bottom" : "top")); }, 28);

            var stop = QAUi.Child(s_bar, "Stop");
            stop.anchorMin = new Vector2(1, 0); stop.anchorMax = new Vector2(1, 1); stop.pivot = new Vector2(1, 0.5f);
            stop.offsetMin = new Vector2(-218, 12); stop.offsetMax = new Vector2(-12, -12);
            s_stop = QAUi.Button(stop, "Stop", QAUi.Danger, OnStop, 30);

            s_root.AddComponent<QAHudTicker>();
        }

        static void Place()
        {
            if (s_bottom) QAUi.BottomBand(s_bar, 150, 130, 8, 8);   // stays above a bottom banner ad
            else QAUi.TopBand(s_bar, 8, 130, 8, 8);
        }

        static void OnStop()
        {
            var r = QARunner.Instance;
            if (r == null || r.State == RunState.Idle) return;
            if (Time.realtimeSinceStartup <= s_stopArmedUntil)
            {
                s_stopArmedUntil = -1;
                QALog.Info(Module, "Stop confirmed");
                r.Stop("HUD Stop button");
            }
            else
            {
                s_stopArmedUntil = Time.realtimeSinceStartup + 3f;
                QALog.Info(Module, "Stop tapped once: tap again within 3 s to stop the run");
            }
        }

        internal static void Tick()
        {
            if (s_root == null) return;
            var r = QARunner.Instance;
            var running = r != null && r.State != RunState.Idle;
            QAOverlays.Apply(s_canvas, s_group, running);
            if (!running) return;

            var armed = Time.realtimeSinceStartup <= s_stopArmedUntil;
            QAUi.SetLabel(s_stop, r.State == RunState.Stopping ? "Stopping" : armed ? "Tap again" : "Stop");
            s_stop.interactable = r.State != RunState.Stopping;

            var run = r.Current;
            var done = run?.tests.Count ?? 0;
            var clock = System.TimeSpan.FromSeconds(r.RunClock);
            var line1 = $"<b>QA {run?.suite}</b>  {done}/{r.PlannedCount}  ·  {(int)clock.TotalMinutes}:{clock.Seconds:00}  ·  {ResultNames.Of(r.CurrentMode)}";
            string line2;
            if (r.State == RunState.Stopping) line2 = "stopping after the current step...";
            else if (r.State == RunState.WaitingAssist) line2 = $"{r.CurrentTest?.Id}: waiting for you (see the prompt)";
            else if (r.CurrentTest != null) line2 = $"{r.CurrentTest.Id}  {QAUi.Plain(r.CurrentContext?.CurrentStep ?? r.CurrentTest.Title)}";
            else line2 = "preparing: probe self-tests and environment check";
            if (line2.Length > 60) line2 = line2.Substring(0, 58) + "...";   // two lines fit the bar
            var text = line1 + "\n" + line2;
            if (s_text.text != text) s_text.text = text;                 // rebuild the mesh only on change
        }
    }

    public sealed class QAHudTicker : MonoBehaviour { void Update() => QAHud.Tick(); }
}
