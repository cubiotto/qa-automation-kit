using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QA.Automation
{
    /// L-INPUT for uGUI (RULES R7.6, KB section 4): a BaseInput set as the input module's inputOverride. A tap is one
    /// synthetic touch, Began in one frame and Ended in the next, so the game's own EventSystem raycasts it and
    /// clicks whatever is really on screen at that point. Real touches pass through untouched, and the override is
    /// installed only while a run is active. It never reports 3 touches (the Cheat Panel gesture, KB section 4).
    /// The game's board reads UnityEngine.Input directly, so board taps can't come through here (spike S3).
    public sealed class QAUIInput : BaseInput
    {
        const string Module = "input";
        const int FingerId = 71;
        static QAUIInput s_instance;
        BaseInputModule _module;

        // pending synthetic touch
        bool _pending; Vector2 _point; int _beganFrame = -1; int _endedFrame = -1;

        public static QAUIInput Instance => s_instance;
        public static bool Installed => s_instance != null && s_instance._module != null && s_instance._module.inputOverride == s_instance;

        public static void Install()
        {
            if (s_instance == null)
            {
                var go = new GameObject("QA.Automation.UIInput") { hideFlags = HideFlags.HideAndDontSave };
                DontDestroyOnLoad(go);
                s_instance = go.AddComponent<QAUIInput>();
            }
            s_instance.Attach();
        }

        public static void Uninstall()
        {
            if (s_instance == null || s_instance._module == null) return;
            if (s_instance._module.inputOverride == s_instance) s_instance._module.inputOverride = null;
            QALog.Info(Module, "input override removed from " + s_instance._module.GetType().Name);
            s_instance._module = null;
        }

        bool Attach()
        {
            var es = EventSystem.current;
            var module = es != null ? es.currentInputModule : null;
            if (module == null) return false;
            if (module.inputOverride == this && _module == module) return true;
            _module = module;
            module.inputOverride = this;
            QALog.Info(Module, $"input override installed on {module.GetType().Name} ({module.gameObject.name})");
            return true;
        }

        /// Centre of the target on screen, in pixels.
        public static Vector2 ScreenPointOf(GameObject target)
        {
            var rt = target.transform as RectTransform;
            if (rt == null) throw new InvalidOperationException(target.name + " is not a UI element (no RectTransform)");
            var canvas = target.GetComponentInParent<Canvas>();
            var root = canvas != null ? canvas.rootCanvas : null;
            var cam = root == null || root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            return RectTransformUtility.WorldToScreenPoint(cam, (corners[0] + corners[2]) / 2f);
        }

        /// Taps the centre of target through the real EventSystem. Throws when the tap would land somewhere else
        /// (another UI element covers the target) or the target can't be clicked.
        public IEnumerator Tap(GameObject target, string what)
        {
            if (target == null) throw new InvalidOperationException($"tap '{what}': target not found");
            if (!target.activeInHierarchy) throw new InvalidOperationException($"tap '{what}': {PathOf(target)} is not active");
            var deadline = Time.realtimeSinceStartup + 5f;
            while (!Attach())
            {
                if (Time.realtimeSinceStartup > deadline) throw new InvalidOperationException($"tap '{what}': no EventSystem input module");
                yield return null;
            }
            var selectable = target.GetComponent<Selectable>();
            if (selectable != null && !selectable.IsInteractable()) throw new InvalidOperationException($"tap '{what}': {PathOf(target)} is not interactable");

            QAOverlays.InjectingTap = true;                     // our HUD/prompt don't take this tap
            try
            {
                yield return null;                               // let the overlays apply it before the raycast
                var point = ScreenPointOf(target);
                var hit = FirstHit(point);
                var handler = hit == null ? null : ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
                var expected = ExecuteEvents.GetEventHandler<IPointerClickHandler>(target) ?? target;
                if (hit == null) throw new InvalidOperationException($"tap '{what}' at {Fmt(point)}: nothing on screen takes the tap");
                if (handler != expected) throw new InvalidOperationException($"tap '{what}' at {Fmt(point)}: blocked by {PathOf(hit)} (expected {PathOf(expected)})");

                _point = point; _beganFrame = -1; _endedFrame = -1; _pending = true;
                QALog.Info(Module, $"tap {what} at {Fmt(point)} -> {PathOf(expected)}");
                deadline = Time.realtimeSinceStartup + 3f;
                while (_pending)
                {
                    if (Time.realtimeSinceStartup > deadline) { _pending = false; throw new InvalidOperationException($"tap '{what}': the input module didn't read the injected touch within 3 s"); }
                    yield return null;
                }
            }
            finally { QAOverlays.InjectingTap = false; _pending = false; }
        }

        static GameObject FirstHit(Vector2 point)
        {
            var es = EventSystem.current;
            var results = new List<RaycastResult>();
            es.RaycastAll(new PointerEventData(es) { position = point }, results);
            return results.Count > 0 ? results[0].gameObject : null;
        }

        public static string PathOf(GameObject go)
        {
            if (go == null) return "(none)";
            var names = new List<string>();
            for (var t = go.transform; t != null; t = t.parent) names.Add(t.name);
            names.Reverse();
            return string.Join("/", names);
        }

        static string Fmt(Vector2 p) => $"({QALog.Num(p.x, "0")},{QALog.Num(p.y, "0")})";

        // -------------------------------------------------------------- BaseInput overrides
        bool Injecting()
        {
            if (!_pending) return false;
            var f = Time.frameCount;
            if (_beganFrame < 0) _beganFrame = f;
            else if (f > _beganFrame && _endedFrame < 0) _endedFrame = f;
            else if (_endedFrame >= 0 && f > _endedFrame) { _pending = false; return false; }
            return true;
        }

        public override int touchCount => Injecting() ? 1 : base.touchCount;

        public override Touch GetTouch(int index)
        {
            if (!Injecting()) return base.GetTouch(index);
            var began = Time.frameCount == _beganFrame;
            return new Touch
            {
                fingerId = FingerId, position = _point, rawPosition = _point, deltaPosition = Vector2.zero,
                phase = began ? TouchPhase.Began : TouchPhase.Ended, tapCount = 1, type = TouchType.Direct, pressure = 1f, maximumPossiblePressure = 1f,
            };
        }

        public override bool touchSupported => true;
        public override bool mousePresent => !_pending && base.mousePresent;
    }
}
