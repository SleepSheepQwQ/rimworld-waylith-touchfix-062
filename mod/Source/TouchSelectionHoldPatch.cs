using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AgentTouchFix
{
    /// <summary>
    /// Keep a raw touch press from arming RimWorld's mouse drag box before the touch
    /// gesture engine has classified it as a long-press drag.
    ///
    /// Waylith's WindowInputBridge mirrors every touch press to a left MouseDown
    /// immediately. Selector.HandleMapClicks therefore sets DragBox.active before
    /// TouchGestureEngine has decided whether the gesture is a pan or a drag. A
    /// short horizontal swipe consequently looks like a selection box even though
    /// PortUI classifies it as Pan.
    ///
    /// We leave the mirrored mouse button state and all desktop input untouched.
    /// The selector's initial touch MouseDown is skipped, and a box is created on
    /// the GUI thread only after PortUI emits DragBegin (which happens after HoldMs
    /// and movement). Tap, pan, UI gestures and two-finger gestures never arm it.
    /// </summary>
    internal static class TouchSelectionHoldPatch
    {
        private static readonly object Sync = new object();

        private static bool _touchActive;
        private static bool _armRequested;
        private static bool _clearRequested;
        private static float _startX;
        private static float _startY;

        private static readonly BindingFlags InstanceFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static string StateName(object engine)
        {
            if (engine == null) return "";
            try
            {
                Type type = engine.GetType();
                FieldInfo state = type.GetField("state", InstanceFlags);
                object value = state?.GetValue(engine);
                return value == null ? "" : Enum.GetName(value.GetType(), value) ?? "";
            }
            catch { return ""; }
        }

        internal static bool Enqueue_Prefix(int signal, float x, float y)
        {
            try
            {
                TouchSignalKind kind = TouchSignals.Classify(signal);
                lock (Sync)
                {
                    switch (kind)
                    {
                        case TouchSignalKind.Cursor:
                            _touchActive = true;
                            _armRequested = false;
                            _clearRequested = false;
                            _startX = x;
                            _startY = y;
                            break;

                        case TouchSignalKind.DragBegin:
                            if (_touchActive && ToolPatches.CurTool == null)
                            {
                                _armRequested = true;
                                _clearRequested = false;
                            }
                            break;

                        case TouchSignalKind.Pan:
                        case TouchSignalKind.Scroll:
                            // A pre-hold move is a camera/list gesture. It must not
                            // turn into a selector drag later in the same touch.
                            if (_touchActive && !_armRequested)
                                _clearRequested = true;
                            break;

                        case TouchSignalKind.Tap:
                        case TouchSignalKind.DoubleTap:
                        case TouchSignalKind.Context:
                        case TouchSignalKind.DragEnd:
                        case TouchSignalKind.ToolBegin:
                        case TouchSignalKind.ToolMove:
                        case TouchSignalKind.ToolEnd:
                        case TouchSignalKind.ToolCancel:
                        case TouchSignalKind.Pause:
                        case TouchSignalKind.CyclePawn:
                            // Keep the state until TouchGestureEngine.Up has
                            // returned to Idle so a same-frame MouseUp can finish
                            // an already armed drag box.
                            break;
                    }
                }
            }
            catch { }
            return true;
        }

        /// <summary>
        /// WindowInputBridge raises the synthetic left MouseDown before PortUI publishes its
        /// first Cursor signal.  The Enqueue-only latch therefore cannot protect the very first
        /// Selector.HandleMapClicks call.  The bridge calls this from its OnButton prefix so the
        /// selector sees a touch-owned press even when the semantic gesture signal is still queued.
        ///
        /// Only the primary non-mouse pointer is accepted.  Hardware mouse input and the second
        /// finger of a pinch stay on the vanilla path.
        /// </summary>
        internal static void BridgePrimaryButton(bool down)
        {
            lock (Sync)
            {
                if (down)
                {
                    _touchActive = true;
                    _armRequested = false;
                    _clearRequested = false;
                }
                else
                {
                    // Let the real MouseUp finish an already armed box.  A later Up/Cancel
                    // signal still clears the remaining semantic state.
                    _touchActive = false;
                    _armRequested = false;
                }
            }
        }

        /// <summary>
        /// Skip only the synthetic touch left-button down before a long-press drag
        /// has been confirmed. Mouse and non-left-button input remains vanilla.
        /// </summary>
        internal static bool HandleMapClicks_Prefix()
        {
            try
            {
                ApplyPendingBox();
                Event current = Event.current;
                if (current == null || current.type != EventType.mouseDown || current.button != 0)
                    return true;

                lock (Sync)
                    return !_touchActive;
            }
            catch (Exception error)
            {
                Refl.Warn("touch selection hold: " + error.Message);
                return true;
            }
        }

        internal static void SecondDown_Prefix()
        {
            lock (Sync)
            {
                if (!_touchActive) return;
                _armRequested = false;
                _clearRequested = true;
            }
        }

        internal static void Up_Postfix(object __instance)
        {
            try
            {
                // A remaining finger after a pinch enters Resume; the touch is
                // still live and must continue to suppress the initial mouse down.
                if (StateName(__instance) == "Resume") return;
            }
            catch { }

            lock (Sync)
            {
                _touchActive = false;
                _armRequested = false;
                _clearRequested = false;
            }
        }

        internal static void Cancel_Postfix()
        {
            lock (Sync)
            {
                _touchActive = false;
                _armRequested = false;
                _clearRequested = true;
            }
        }

        private static void ApplyPendingBox()
        {
            bool arm;
            bool clear;
            float x, y;
            lock (Sync)
            {
                arm = _touchActive && _armRequested;
                clear = _clearRequested;
                x = _startX;
                y = _startY;
                if (clear) _clearRequested = false;
                if (arm) _armRequested = false;
            }

            if (clear) ClearDragBox();
            if (!arm) return;

            try
            {
                if (Find.CurrentMap == null || Find.Selector == null) return;
                float scale = Prefs.UIScale;
                if (scale <= 0f) return;

                Vector3 start = UI.UIToMapPosition(
                    new Vector2(x / scale, (Screen.height - y) / scale));
                DragBox box = Find.Selector.dragBox;
                if (box == null) return;
                box.start = start;
                box.active = true;
                Refl.Info("touch selection hold: drag box armed after long press");
            }
            catch (Exception error)
            {
                Refl.Warn("touch selection hold: arm failed: " + error.Message);
            }
        }

        private static void ClearDragBox()
        {
            try
            {
                if (Find.Selector?.dragBox != null)
                    Find.Selector.dragBox.active = false;
            }
            catch { }
        }
    }
}
