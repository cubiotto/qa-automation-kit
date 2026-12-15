using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace QA.Automation
{
    /// The play bar (WP-V2; revamped in WP-UX, D-059): shown while a Live Check runs and the QA panel is closed. It
    /// sits in the empty band under the game header (Move bar: at the bottom) and says what to do next: "Live Check · <test case> · step i of n",
    /// "Next: Win the level", and the counts. A failure shows as a red banner at the top for 10 s. Only the buttons
    /// take taps (the board reads Physics2D, not uGUI, KB section 4): Details opens Check while I play, Skip step
    /// closes the current step, Move bar flips it to the bottom and back, Stop needs two taps within 3 s.
    public static class QAValidatorHud
    {
        const string Module = "valbar";
        const float FailShowSec = 10f;
        static GameObject s_root;
        static Canvas s_canvas;
        static CanvasGroup s_group;
        static RectTransform s_bar, s_toast;
        static Text s_text, s_toastText;
        static Button s_stop, s_next;
        static float s_stopArmedUntil = -1;
        static bool s_bottom;

        public static bool Visible => s_canvas != null && s_canvas.enabled;
        public static string Text => s_text != null ? s_text.text : "";

        public static void Show()
        {
            if (s_root == null) Build();
            Tick();
        }

        static void Build()
        {
            var safe = QAUi.Canvas("QA.Automation.ValidatorBar", QAUi.OrderHud + 1, out s_root);
            s_canvas = s_root.GetComponent<Canvas>();
            s_group = s_root.AddComponent<CanvasGroup>();

            s_bar = QAUi.Child(safe, "Bar");
            Place();
            QAUi.Panel(s_bar, QAUi.Ground, false);                         // opaque: the game showed through a 95 % bar (linear colour space)
            var text = QAUi.Child(s_bar, "Text"); QAUi.Stretch(text, 26, 400, 12, 10);
            s_text = QAUi.Label(text, "", 28, TextAnchor.MiddleLeft);
            s_text.lineSpacing = 1.05f;
            // 2 x 2 buttons on the right; the rest of the bar lets taps through to the game
            var buttons = QAUi.Child(s_bar, "Buttons");
            buttons.anchorMin = new Vector2(1, 0); buttons.anchorMax = new Vector2(1, 1); buttons.pivot = new Vector2(1, 0.5f);
            buttons.offsetMin = new Vector2(-392, 8); buttons.offsetMax = new Vector2(-8, -8);
            string[] names = { "Details", "Skip step", "Move bar", "Stop" };
            for (int i = 0; i < names.Length; i++)
            {
                var b = QAUi.Child(buttons, names[i].Replace(' ', '_'));
                b.anchorMin = new Vector2(i % 2 * 0.5f, i < 2 ? 0.5f : 0f); b.anchorMax = new Vector2(i % 2 * 0.5f + 0.5f, i < 2 ? 1f : 0.5f);
                b.offsetMin = new Vector2(5, 4); b.offsetMax = new Vector2(-5, -4);
                var n = names[i];
                var btn = QAUi.Button(b, n, n == "Stop" ? QAUi.StopRed : n == "Details" ? QAUi.Primary : QAUi.Surface2, () => OnButton(n), 27);
                if (n == "Stop") s_stop = btn;
                if (n == "Skip step") s_next = btn;
            }

            s_toast = QAUi.Child(safe, "Failure"); QAUi.TopBand(s_toast, 30, 170, 24, 24);
            QAUi.Panel(s_toast, new Color(0.35f, 0.12f, 0.1f, 0.96f), false);
            var tt = QAUi.Child(s_toast, "Text"); QAUi.Stretch(tt, 34, 30, 18, 14);
            s_toastText = QAUi.Label(tt, "", 32);
            s_toast.gameObject.SetActive(false);

            s_root.AddComponent<QAValidatorHudTicker>();
        }

        /// Default: the band under the gameplay header (fossil counter) and above the board, which DinoDoku leaves empty
        /// (seen on BlueStacks); on Home it only covers the chapter title. The mockup's bottom place covered Home's Play
        /// button and the boosters (BlueStacks, 2026-10-05), so the bottom (above the banner ad) is the Move choice.
        static void Place()
        {
            if (s_bottom) QAUi.BottomBand(s_bar, 150, 176, 8, 8);
            else QAUi.TopBand(s_bar, 372, 176, 8, 8);
        }

        static void OnButton(string name)
        {
            switch (name)
            {
                case "Details": QALog.Info(Module, "Details"); QAPanel.Open(QAPanel.Tab.Check); break;
                case "Skip step": QAValidator.NextStep(); break;
                case "Move bar": s_bottom = !s_bottom; Place(); QALog.Info(Module, "bar moved to the " + (s_bottom ? "bottom" : "top")); break;
                case "Stop":
                    if (Time.realtimeSinceStartup <= s_stopArmedUntil) { s_stopArmedUntil = -1; QALog.Info(Module, "Stop confirmed"); QAValidator.Stop("bar Stop button"); }
                    else { s_stopArmedUntil = Time.realtimeSinceStartup + 3f; QALog.Info(Module, "Stop tapped once: tap again within 3 s to end the check"); }
                    break;
            }
        }

        internal static void Tick()
        {
            if (s_root == null) return;
            var shown = QAValidator.Active && !QAPanel.IsOpen && !QAResultsViewer.IsOpen;
            QAOverlays.Apply(s_canvas, s_group, shown);
            if (!shown) return;

            var armed = Time.realtimeSinceStartup <= s_stopArmedUntil;
            QAUi.SetLabel(s_stop, QAValidator.State == "stopping" ? "Stopping" : armed ? "Tap again" : "Stop");
            s_stop.interactable = QAValidator.Running;
            var engine = QAValidator.Engine;
            s_next.interactable = QAValidator.Running && engine?.CurrentStep != null;
            // step 4 (owner 2026-10-13): Free play has no steps, so no Skip step button
            var hasSteps = engine == null || engine.Scenario != null;
            if (s_next.gameObject.activeSelf != hasSteps) s_next.gameObject.SetActive(hasSteps);

            string text;
            if (!QAValidator.Running || engine == null)
                text = $"<b>Live Check</b>\n<b><size=34>{(QAValidator.State == "fixture" ? "Setting up the start…" : QAValidator.State == "stopping" ? "Stopping…" : "Starting…")}</size></b>";
            else
            {
                var c = engine.Counts();
                var uc = QAUnlockMonitor.Engine?.Counts() ?? new ValCounts();   // WP-V4: unlock checkpoints count too
                var rc = QALiveResume.Counts(QAValidator.Session);               // step 4b-d: Saved progress while you play
                uc.pass += rc.pass; uc.fail += rc.fail;
                var gc = GameRulesEngine.Count(QAValidator.Session?.rules);       // step 4b-e: Game rules while you play
                uc.pass += gc.pass; uc.fail += gc.fail;
                var name = engine.Scenario != null ? QAPanel.ScenarioName(engine.Scenario) : "Free play";
                var steps = engine.Steps.Count;
                var cur = engine.CurrentStep;
                var stepNo = cur != null ? engine.Steps.ToList().IndexOf(cur) + 1 : steps;
                var failed = c.fail + uc.fail;
                text = $"<size=24><color={QAUi.T3}>Live Check · {QAUi.Plain(Short(name, 24))}{(steps > 0 ? $" · step {stepNo} of {steps}" : "")} · {QAWords.Clock(QAValidator.Now)}</color></size>\n" +
                       $"<b><size=34>{QAUi.Plain(Short(QAPanel.NextLine(engine), 32))}</size></b>\n" +
                       $"{c.pass + c.fail + uc.pass + uc.fail} checked · <color={(failed > 0 ? QAUi.Red : QAUi.T2)}>{failed} failed</color>" + (c.unexpected > 0 ? $" · <color={QAUi.Yellow}>{c.unexpected} extra</color>" : "");
            }
            if (s_text.text != text) s_text.text = text;
            Toast();
        }

        /// The last failure, at the top for 10 s: "game_start failed · attempts sent 5, expected 1".
        static void Toast()
        {
            var failing = QAValidator.Running && Time.realtimeSinceStartup - QAValidator.LastFailAt < FailShowSec;
            s_toast.gameObject.SetActive(failing);
            if (!failing) return;
            var last = QAValidator.LastRow;
            var lastU = QAUnlockMonitor.LastRow;
            string what;
            if (lastU != null && lastU.verdict == "FAIL" && (last == null || last.verdict != "FAIL" || lastU.t >= last.t))
                what = $"<b>{QAUi.Plain(QAWords.Feature(lastU.feature))} (level {lastU.level}) failed</b>\n<size=30>expected {QAUi.Plain(lastU.expected)}, on screen {QAUi.Plain(lastU.screen ?? "not shown")}</size>";
            else if (last != null && last.verdict == "FAIL")
                what = $"<b>{QAUi.Plain(last.@event)} failed</b>\n<size=30>{QAUi.Plain(Short(string.Join("; ", last.checks.Where(k => k.verdict == "FAIL").Select(QAValidatePanel.Says)), 70))}</size>";
            else what = "<b>A check failed</b>\n<size=30>tap Details to see it</size>";
            if (s_toastText.text != what) s_toastText.text = what;
        }

        static string Short(string s, int n) => s == null ? "" : s.Length <= n ? s : s.Substring(0, n - 1) + "…";
    }

    public sealed class QAValidatorHudTicker : MonoBehaviour { void Update() => QAValidatorHud.Tick(); }
}
