using System;
using UnityEngine;
using UnityEngine.UI;

namespace QA.Automation
{
    /// Finds the game's cheat-panel content and a button to copy (game-specific; SIGNATURE_INDEX section 3).
    public interface ICheatPanelLocator
    {
        /// The layout container the entry is added to, or null while the panel doesn't exist yet.
        Transform FindContentRoot();
        /// A button inside that container whose look the entry copies.
        Button FindTemplateButton(Transform content);
        /// Sets the visible label of the copied button (the text component type is game-specific, e.g. TMP).
        void SetLabel(GameObject entry, string text);
        /// Hierarchy path for logs and the KB, e.g. "CheatMenuUI/Scroll View/Viewport/Content".
        string Describe();
        /// Closes the game's cheat panel the way a player would; true if it was open. An open panel covers the
        /// game (and may block its input), so the QA panel closes it before it opens.
        bool ClosePanel();
    }

    /// Adds the "QA Automation" row to the game's cheat panel at runtime (RULES R1.2, D-003). It copies one of the
    /// panel's own buttons, so it matches the game's style. The prefab and scene are never edited, and the copy's
    /// serialized click handlers are replaced, so the copied button's original action never runs.
    public static class QACheatPanelEntry
    {
        public const string EntryName = "QA_Automation_Entry";
        public const string Label = "QA Automation";
        const string Module = "panel";

        public static bool Injected { get; private set; }
        public static string Where { get; private set; } = "";
        public static string LastError { get; private set; } = "";

        /// Idempotent: call it repeatedly (e.g. every second); it injects once per panel instance.
        public static bool TryInject(ICheatPanelLocator locator, Action onClick)
        {
            try
            {
                var content = locator.FindContentRoot();
                if (content == null) return false;                       // panel not created yet
                if (content.Find(EntryName) != null) return true;        // already there

                var template = locator.FindTemplateButton(content);
                if (template == null) { Fail($"no template button under {locator.Describe()}"); return false; }

                var entry = UnityEngine.Object.Instantiate(template.gameObject, content, false);
                entry.name = EntryName;
                entry.transform.SetAsFirstSibling();
                var button = entry.GetComponent<Button>();
                button.onClick = new Button.ButtonClickedEvent();       // drops the copied persistent calls
                button.onClick.AddListener(() =>
                {
                    var closed = false;
                    try { closed = locator.ClosePanel(); } catch (Exception e) { QALog.Warn(Module, "could not close the cheat panel: " + e.Message); }
                    QALog.Info(Module, "cheat panel entry tapped" + (closed ? "; cheat panel closed" : ""));
                    onClick();
                });
                locator.SetLabel(entry, Label);

                Injected = true;
                Where = $"{locator.Describe()}/{EntryName} (index 0 of {content.childCount})";
                LastError = "";
                QALog.Info(Module, $"injected cheat panel entry at {Where}");
                return true;
            }
            catch (Exception e) { Fail(e.GetType().Name + ": " + e.Message); return false; }
        }

        static void Fail(string why)
        {
            if (why == LastError) return;                               // log each distinct failure once
            LastError = why;
            QALog.Error(Module, $"cheat panel injection failed: {why}. Fallback: debug console command 'qa.open'");
        }
    }
}
