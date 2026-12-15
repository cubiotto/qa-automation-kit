using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace QA.Automation
{
    /// Code-built uGUI helpers for the QA overlays (SIGNATURE_INDEX section 3.1). No prefab and no game asset:
    /// everything uses the built-in font and plain Images. Reference resolution 1080x1920 (portrait game).
    internal static class QAUi
    {
        public const int OrderHud = 31990, OrderPrompt = 31995, OrderPanel = 32000, OrderViewer = 32001;

        // Opaque. The game renders in linear colour space, where even alpha 0.985 let the Cheat Panel show through
        // visibly (~5 % in sRGB, measured on a BlueStacks screenshot).
        public static readonly Color Bg = new Color(0.06f, 0.08f, 0.1f, 1f);
        public static readonly Color Card = new Color(0.14f, 0.17f, 0.21f, 1f);
        public static readonly Color CardSelected = new Color(0.16f, 0.3f, 0.52f, 1f);
        public static readonly Color Accent = new Color(0.2f, 0.45f, 0.85f, 1f);
        public static readonly Color Danger = new Color(0.8f, 0.25f, 0.2f, 1f);
        public static readonly Color Muted = new Color(0.3f, 0.33f, 0.38f, 1f);
        public static readonly Color Good = new Color(0.16f, 0.58f, 0.3f, 1f);
        public static readonly Color Amber = new Color(0.72f, 0.52f, 0.05f, 1f);

        // WP-UX palette (the approved mockups): ground, surfaces, text greys and the result tints
        public static readonly Color Ground = Hex("#0E141B"), Surface = Hex("#18212C"), Surface2 = Hex("#222D3A"), Field = Hex("#0B1016");
        public static readonly Color Go = Hex("#1F8A4C"), Primary = Hex("#2F6FD6"), StopRed = Hex("#8E2D21");
        public static readonly Color FailBg = Hex("#3A1D1D"), PassBg = Hex("#13361F"), WarnBg = Hex("#4A3510"), InfoBg = Hex("#1A2C4A");
        public static readonly Color Text2 = Hex("#C3CCD6"), Text3 = Hex("#A9B4C0"), Link = Hex("#8DB8FF");
        public const string T2 = "#C3CCD6", T3 = "#A9B4C0", Red = "#FF9C8F", Green = "#8EE6B0", Yellow = "#F2C14E";

        public static Color Hex(string html) => ColorUtility.TryParseHtmlString(html, out var c) ? c : Color.magenta;

        static Font s_font;
        public static Font Font => s_font != null ? s_font : (s_font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));

        /// Banner colour for a run or test result (REPORT_FORMATS section 1 vocabulary).
        public static Color ResultColor(string result)
        {
            switch (result)
            {
                case "PASS": return Good;
                case "KNOWN": case "ABORTED": case "INCOMPLETE": return Amber;
                case "SKIPPED": case null: case "": return Muted;
                default: return Danger;
            }
        }

        /// Rich-text colour of a result word inside a label.
        public static string ResultHex(string result)
        {
            switch (result)
            {
                case "PASS": return "#5fd38a";
                case "KNOWN": case "ABORTED": case "INCOMPLETE": return "#f0c040";
                case "SKIPPED": return "#9aa3ad";
                default: return "#ff7a6e";
            }
        }

        public static string TierBadge(string tier, int count) =>
            $"<color={(tier == "T1" ? "#5fd38a" : tier == "T2" ? "#f0c040" : "#c79bff")}>{tier} {count}</color>";

        /// A ScreenSpaceOverlay canvas above the game (DontDestroyOnLoad) with a safe-area child for content.
        public static RectTransform Canvas(string name, int order, out GameObject root)
        {
            root = new GameObject(name);
            UnityEngine.Object.DontDestroyOnLoad(root);
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();
            var safe = Child(root.transform, "Safe");
            Stretch(safe);
            safe.gameObject.AddComponent<QASafeArea>();
            return safe;
        }

        public static RectTransform Child(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static void Stretch(RectTransform rt, float left = 0, float right = 0, float top = 0, float bottom = 0)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom); rt.offsetMax = new Vector2(-right, -top);
        }

        /// Full-width band anchored to the top of the parent: `top` from the top edge, `height` tall.
        public static void TopBand(RectTransform rt, float top, float height, float left = 0, float right = 0)
        {
            rt.anchorMin = new Vector2(0, 1); rt.anchorMax = new Vector2(1, 1); rt.pivot = new Vector2(0.5f, 1);
            rt.offsetMin = new Vector2(left, -top - height); rt.offsetMax = new Vector2(-right, -top);
        }

        /// Full-width band anchored to the bottom of the parent.
        public static void BottomBand(RectTransform rt, float bottom, float height, float left = 0, float right = 0)
        {
            rt.anchorMin = new Vector2(0, 0); rt.anchorMax = new Vector2(1, 0); rt.pivot = new Vector2(0.5f, 0);
            rt.offsetMin = new Vector2(left, bottom); rt.offsetMax = new Vector2(-right, bottom + height);
        }

        /// Horizontal slice [x0, x1] (0..1 of the parent width), full height.
        public static void Columns(RectTransform rt, float x0, float x1, float gap = 8)
        {
            rt.anchorMin = new Vector2(x0, 0); rt.anchorMax = new Vector2(x1, 1);
            rt.offsetMin = new Vector2(gap / 2, 0); rt.offsetMax = new Vector2(-gap / 2, 0);
        }

        public static Image Panel(RectTransform rt, Color color, bool blocksTaps)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = blocksTaps;
            return img;
        }

        public static Text Label(RectTransform rt, string text, int size, TextAnchor align = TextAnchor.UpperLeft, Color? color = null)
        {
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Font; t.fontSize = size; t.color = color ?? Color.white; t.alignment = align;
            t.supportRichText = true; t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Truncate;
            t.text = text;
            return t;
        }

        public static Button Button(RectTransform rt, string label, Color color, UnityAction onClick, int size = 36)
        {
            Panel(rt, color, true);
            var b = rt.gameObject.AddComponent<Button>();
            var colors = b.colors; colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f); colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.5f); b.colors = colors;
            if (onClick != null) b.onClick.AddListener(onClick);
            var l = Child(rt, "Label"); Stretch(l, 8, 8, 4, 4);
            Label(l, label, size, TextAnchor.MiddleCenter);
            return b;
        }

        public static void SetLabel(Button b, string text) { var t = b.GetComponentInChildren<Text>(); if (t != null) t.text = text; }

        /// A big task card (WP-UX home screen): a bold title and a muted line, left-aligned, the whole card a button.
        public static Button CardButton(RectTransform rt, string title, string sub, UnityAction onClick, Color? bg = null)
        {
            Panel(rt, bg ?? Surface, true);
            var b = rt.gameObject.AddComponent<Button>();
            var colors = b.colors; colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f); colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.5f); b.colors = colors;
            if (onClick != null) b.onClick.AddListener(onClick);
            var l = Child(rt, "Label"); Stretch(l, 34, 30, 30, 26);
            var t = Label(l, $"<b>{title}</b>\n<size=33><color={T3}>{sub}</color></size>", 44, TextAnchor.UpperLeft);
            t.lineSpacing = 1.1f;
            return b;
        }

        /// A row of choice buttons; the selected one is blue. Returns the buttons in order.
        public static Button[] Segmented(RectTransform rt, string[] labels, int size, Action<int> onPick)
        {
            var list = new Button[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                var c = Child(rt, "Choice_" + i); Columns(c, i / (float)labels.Length, (i + 1) / (float)labels.Length, 12);
                var n = i;
                list[i] = Button(c, labels[i], Surface2, () => onPick(n), size);
            }
            return list;
        }

        public static void Select(Button[] buttons, int selected)
        {
            for (int i = 0; i < buttons.Length; i++) buttons[i].GetComponent<Image>().color = i == selected ? Primary : Surface2;
        }

        /// A vertical scroll view filling `rt`; returns the content that rows are added to.
        public static RectTransform Scroll(RectTransform rt, float spacing = 8)
        {
            Panel(rt, new Color(0, 0, 0, 0.25f), true);                  // a graphic, so drags on empty space scroll
            rt.gameObject.AddComponent<RectMask2D>();
            var sr = rt.gameObject.AddComponent<ScrollRect>();
            var content = Child(rt, "Content");
            content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1); content.pivot = new Vector2(0.5f, 1);
            content.offsetMin = Vector2.zero; content.offsetMax = Vector2.zero;
            var v = content.gameObject.AddComponent<VerticalLayoutGroup>();
            v.childControlWidth = true; v.childControlHeight = true; v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            v.spacing = spacing; v.padding = new RectOffset(10, 10, 10, 10);
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            sr.content = content; sr.viewport = rt; sr.horizontal = false; sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped; sr.scrollSensitivity = 40; sr.inertia = true;
            return content;
        }

        /// A list row sized to its text. With onClick it's a button; the returned Text can be updated later.
        public static Text Row(RectTransform content, string text, int size, Color bg, UnityAction onClick = null, string name = "Row")
        {
            var row = Child(content, name);
            var v = row.gameObject.AddComponent<VerticalLayoutGroup>();
            v.childControlWidth = true; v.childControlHeight = true; v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            v.padding = new RectOffset(18, 18, 14, 14);
            var img = Panel(row, bg, onClick != null);
            if (onClick != null)
            {
                var b = row.gameObject.AddComponent<Button>();
                b.targetGraphic = img;
                b.onClick.AddListener(onClick);
            }
            var l = Child(row, "Text");
            var t = Label(l, text, size);
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        public static void Clear(RectTransform content)
        {
            for (int i = content.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(content.GetChild(i).gameObject);
        }

        /// Plain text for a label: rich-text tags from report data are shown literally.
        public static string Plain(string s) => (s ?? "").Replace("<", "‹").Replace(">", "›");

        public static void Rebuild(RectTransform content) => LayoutRebuilder.MarkLayoutForRebuild(content);
    }

    /// Keeps a RectTransform inside Screen.safeArea (notches, rounded corners, tablets in any aspect).
    public sealed class QASafeArea : MonoBehaviour
    {
        Rect _applied; Vector2Int _screen;

        void Awake() => Update();

        void Update()
        {
            var sa = Screen.safeArea;
            var size = new Vector2Int(Screen.width, Screen.height);
            if (sa == _applied && size == _screen || size.x <= 0 || size.y <= 0) return;
            _applied = sa; _screen = size;
            var rt = (RectTransform)transform;
            rt.anchorMin = new Vector2(sa.xMin / size.x, sa.yMin / size.y);
            rt.anchorMax = new Vector2(sa.xMax / size.x, sa.yMax / size.y);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }
    }

    /// Our overlays hide for the frame a screenshot is taken, so evidence shows the game, not the HUD (R9.4).
    /// They go invisible (CanvasGroup alpha 0) but keep taking taps: in trace mode a capture runs at every step,
    /// and a disabled canvas let a Stop tap fall through to the game (seen on BlueStacks).
    public static class QAOverlays
    {
        public static bool HiddenForCapture { get; internal set; }
        /// True while QAUIInput injects a tap: our overlays must not take a tap meant for the game.
        public static bool InjectingTap { get; internal set; }

        public static void Apply(Canvas canvas, CanvasGroup group, bool shown)
        {
            canvas.enabled = shown;
            group.alpha = shown && !HiddenForCapture ? 1f : 0f;
            group.blocksRaycasts = !InjectingTap;
        }
    }
}
