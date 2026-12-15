using UnityEngine;
using UnityEngine.UI;

namespace QA.Automation
{
    /// The T2 prompt (RULES R1.3): shown before a human step, with the test id, the instruction and a countdown.
    /// Done confirms the step (QAAssist.Confirm); Skip records the test SKIPPED (QAAssist.Decline). It's a card,
    /// not a full-screen overlay, so the person can still reach the game around it.
    public static class QAAssistPrompt
    {
        static GameObject s_root;
        static Canvas s_canvas;
        static CanvasGroup s_group;
        static Text s_title, s_body, s_time;

        public static bool Visible => s_canvas != null && s_canvas.enabled;   // also true while hidden for a capture

        public static void Show()
        {
            if (s_root == null) Build();
            Tick();
        }

        static void Build()
        {
            var safe = QAUi.Canvas("QA.Automation.AssistPrompt", QAUi.OrderPrompt, out s_root);
            s_canvas = s_root.GetComponent<Canvas>();
            s_group = s_root.AddComponent<CanvasGroup>();

            var card = QAUi.Child(safe, "Card");
            card.anchorMin = new Vector2(0.5f, 0.42f); card.anchorMax = new Vector2(0.5f, 0.42f); card.pivot = new Vector2(0.5f, 0.5f);
            card.sizeDelta = new Vector2(1000, 640);
            QAUi.Panel(card, new Color(0.1f, 0.12f, 0.16f, 1f), true);

            var edge = QAUi.Child(card, "Edge"); QAUi.TopBand(edge, 0, 12);
            QAUi.Panel(edge, QAUi.Amber, false);

            var title = QAUi.Child(card, "Title"); QAUi.TopBand(title, 30, 70, 36, 36);
            s_title = QAUi.Label(title, "", 30, TextAnchor.MiddleLeft, new Color(0.95f, 0.8f, 0.4f));

            var body = QAUi.Child(card, "Instruction"); QAUi.Stretch(body, 36, 36, 110, 250);
            s_body = QAUi.Label(body, "", 40);

            var time = QAUi.Child(card, "Time"); QAUi.BottomBand(time, 170, 60, 36, 36);
            s_time = QAUi.Label(time, "", 28, TextAnchor.MiddleLeft, new Color(0.8f, 0.83f, 0.87f));

            var buttons = QAUi.Child(card, "Buttons"); QAUi.BottomBand(buttons, 30, 130, 30, 30);
            var done = QAUi.Child(buttons, "Done"); QAUi.Columns(done, 0f, 0.62f, 20);
            QAUi.Button(done, "Done", QAUi.Good, QAAssist.Confirm, 44);
            var skip = QAUi.Child(buttons, "Skip"); QAUi.Columns(skip, 0.62f, 1f, 20);
            QAUi.Button(skip, "Skip step", QAUi.Muted, QAAssist.Decline, 36);

            s_root.AddComponent<QAAssistPromptTicker>();
        }

        internal static void Tick()
        {
            if (s_root == null) return;
            var pending = QAAssist.PendingTest != null && !QAAssist.Confirmed && !QAAssist.Declined;
            QAOverlays.Apply(s_canvas, s_group, pending);
            if (!pending) return;
            var title = $"Your turn (T2 step)  ·  {QAAssist.PendingTest}";
            if (s_title.text != title) s_title.text = title;
            var body = QAUi.Plain(QAAssist.Instruction);
            if (s_body.text != body) s_body.text = body;
            var time = $"Do the step, then tap Done.  Time left: {Mathf.CeilToInt(QAAssist.SecondsLeft)} s";
            if (s_time.text != time) s_time.text = time;
        }
    }

    public sealed class QAAssistPromptTicker : MonoBehaviour { void Update() => QAAssistPrompt.Tick(); }
}
