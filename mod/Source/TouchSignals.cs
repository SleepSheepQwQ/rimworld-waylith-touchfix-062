using System;
using System.Collections.Generic;

namespace AgentTouchFix
{
    /// <summary>
    /// Semantic names for PortUI's 0.0.47 <c>Ports1de.TouchSignal</c> values.
    /// Numeric values are deliberately not hard-coded: they are resolved from the live enum at
    /// startup, so a reordered enum cannot silently turn a drag-end into a pointer-up or vice versa.
    /// </summary>
    internal enum TouchSignalKind
    {
        Unknown = 0,
        Cursor,
        Tap,
        DoubleTap,
        Context,
        DragBegin,
        DragMove,
        DragEnd,
        Pan,
        Scroll,
        Haptic,
        Pause,
        CyclePawn,
        ToolBegin,
        ToolMove,
        ToolEnd,
        ToolCancel,
        Wheel
    }

    internal static class TouchSignals
    {
        private static readonly Dictionary<int, TouchSignalKind> ByValue =
            new Dictionary<int, TouchSignalKind>();

        private static bool _resolved;

        internal static bool Resolved
        {
            get
            {
                Resolve();
                return ByValue.Count > 0;
            }
        }

        internal static void Resolve()
        {
            if (_resolved) return;
            _resolved = true;

            try
            {
                Type signal = Refl.TPrefer("PortUI", "Ports1de.TouchSignal");
                if (signal == null || !signal.IsEnum)
                {
                    Refl.Warn("Ports1de.TouchSignal not found - 0.0.47 touch signal mapping disabled");
                    return;
                }

                int missing = 0;
                foreach (TouchSignalKind kind in Enum.GetValues(typeof(TouchSignalKind)))
                {
                    if (kind == TouchSignalKind.Unknown) continue;
                    try
                    {
                        object value = Enum.Parse(signal, kind.ToString(), false);
                        ByValue[Convert.ToInt32(value)] = kind;
                    }
                    catch
                    {
                        missing++;
                    }
                }

                if (missing > 0)
                {
                    Refl.Warn("Ports1de.TouchSignal is missing " + missing + " expected member(s)");
                }
                else
                {
                    Refl.Info("Ports1de.TouchSignal resolved (" + ByValue.Count + " members)");
                }
            }
            catch (Exception e)
            {
                Refl.Warn("Ports1de.TouchSignal resolution failed: " + e.Message);
            }
        }

        internal static TouchSignalKind Classify(int value)
        {
            Resolve();
            TouchSignalKind kind;
            return ByValue.TryGetValue(value, out kind) ? kind : TouchSignalKind.Unknown;
        }

        /// <summary>
        /// A signal that finishes the current interaction for tooltip and cursor-parking
        /// purposes. Pan/DragMove/Haptic are intentionally not included: they occur while a finger
        /// is still down or while inertial motion continues.
        /// </summary>
        internal static bool IsGestureEnd(int value)
        {
            switch (Classify(value))
            {
                case TouchSignalKind.Tap:
                case TouchSignalKind.DoubleTap:
                case TouchSignalKind.Context:
                case TouchSignalKind.DragEnd:
                case TouchSignalKind.ToolEnd:
                case TouchSignalKind.ToolCancel:
                case TouchSignalKind.Wheel:
                case TouchSignalKind.Pause:
                case TouchSignalKind.CyclePawn:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Signals whose X/Y are a screen point (top-left physical pixels). Pan and Scroll carry
        /// deltas instead, so they must not be hit-tested as absolute UI coordinates.
        /// </summary>
        internal static bool HasAbsolutePosition(int value)
        {
            switch (Classify(value))
            {
                case TouchSignalKind.Cursor:
                case TouchSignalKind.Tap:
                case TouchSignalKind.DoubleTap:
                case TouchSignalKind.Context:
                case TouchSignalKind.DragBegin:
                case TouchSignalKind.DragEnd:
                case TouchSignalKind.ToolBegin:
                case TouchSignalKind.ToolMove:
                case TouchSignalKind.ToolEnd:
                case TouchSignalKind.Wheel:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Signals after which the last finger is no longer interacting with the UI for cursor
        /// parking purposes. Two-finger gesture-end notifications are excluded because they can
        /// still leave another finger down.
        /// </summary>
        internal static bool IsFinalGestureEnd(int value)
        {
            switch (Classify(value))
            {
                case TouchSignalKind.Tap:
                case TouchSignalKind.DoubleTap:
                case TouchSignalKind.Context:
                case TouchSignalKind.DragEnd:
                case TouchSignalKind.ToolEnd:
                case TouchSignalKind.ToolCancel:
                    return true;
                default:
                    return false;
            }
        }
    }
}
