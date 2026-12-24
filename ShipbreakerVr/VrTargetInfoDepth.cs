using System;
using System.Collections.Generic;
using BBI.Unity.Game;
using BepInEx.Configuration;
using HarmonyLib;
using ShipbreakerVr.Tracking;
using UnityEngine;

namespace ShipbreakerVr;

// The helmet HUD floats about 1.3 m from the eyes, but the target's name, mass, value and distance
// are read while looking at an object much further away, so the text looks doubled. Scale those
// labels about the eye point: same apparent size and place, at the target's own depth.
internal sealed class VrTargetInfoDepth : MonoBehaviour
{
    private const float HudDistance = VrUi.ForwardOffset;
    private const float Nearest = 1f;
    private const float Furthest = 20f; // Beyond this the two eyes' views are practically parallel.

    /// <summary>One HUD element: its authored placement, and the depth-scaled one being shown.</summary>
    private sealed class Panel
    {
        internal RectTransform Rect;
        private Vector3 basePosition, baseScale, shownPosition, shownScale;
        private bool shown;

        internal void Restore()
        {
            if (!shown || !Rect) return;
            shown = false;
            // If the game moved or scaled it meanwhile, its new value is the authored one.
            if (Rect.anchoredPosition3D == shownPosition) Rect.anchoredPosition3D = basePosition;
            if (Rect.localScale == shownScale) Rect.localScale = baseScale;
        }
        internal void Show(Vector3 eyeWorld, float ratio)
        {
            if (shown || !Rect || !Rect.parent) return;
            basePosition = Rect.anchoredPosition3D;
            baseScale = Rect.localScale;
            var eye = Rect.parent.InverseTransformPoint(eyeWorld);
            Rect.localPosition = ViewGeometry.AwayFromEye(Rect.localPosition, eye, ratio);
            Rect.localScale = baseScale * ratio;
            shownPosition = Rect.anchoredPosition3D;
            shownScale = Rect.localScale;
            shown = true;
        }
    }

    /// <summary>Lifts the depth placement of one panel while its mesh is curved from the authored layout.</summary>
    internal readonly struct AuthoredPlacement : IDisposable
    {
        private readonly Panel panel;
        internal AuthoredPlacement(CanvasRenderer renderer)
        {
            panel = null;
            if (lastFrame < 0 || !renderer) return;
            foreach (var item in panels)
            {
                if (!item.Rect || !renderer.transform.IsChildOf(item.Rect)) continue;
                item.Restore();
                panel = item;
                return;
            }
        }
        public void Dispose() { if (panel != null && lastFrame >= 0 && canvas) panel.Show(EyePoint(), ratio); }
    }

    /// <summary>Lifts all placements while the canvas is curved, then places the labels for this frame.</summary>
    internal readonly struct FramePlacement : IDisposable
    {
        private readonly Canvas target;
        internal FramePlacement(Canvas value)
        {
            target = value;
            if (value && value == canvas) RestoreAll();
        }
        public void Dispose() => Place(target);
    }

    private static ConfigEntry<bool> enabledSetting;
    private static AccessTools.FieldRef<ObjectInfoUIController, GrapplingHook> hookOf;
    private static AccessTools.FieldRef<ObjectInfoUIController, InteractionController> interactionOf;
    private static readonly List<Panel> panels = new List<Panel>();
    private static Canvas canvas;
    private static ObjectInfoUIController info;
    private static bool failed;
    private static int lastFrame = -1;
    private static float lastTargetTime = float.NegativeInfinity;
    private static float distance = HudDistance, ratio = 1f; // Smoothed, applied.

    internal static void Configure(ConfigFile config) => enabledSetting = config.Bind("HUD", "TargetInfoAtObjectDepth", true,
        "Show the target's name, mass, value and distance at the target's own depth so the text does not look doubled. Apparent size is unchanged.");

    // Undo the placement once the HUD is no longer being driven (for example after F3).
    private void LateUpdate()
    {
        if (lastFrame < 0 || Time.frameCount - lastFrame <= 2) return;
        RestoreAll();
        lastFrame = -1;
    }

    private static void Place(Canvas target)
    {
        if (failed || !VrHudCurve.IsHelmet(target)) return;
        try
        {
            if (target != canvas || !info) Find(target);
            if (!info) return;
            if (!enabledSetting.Value) { lastFrame = -1; return; }
            UpdateDistance();
            lastFrame = Time.frameCount;
            var eye = EyePoint();
            foreach (var panel in panels) panel.Show(eye, ratio);
        }
        catch (Exception error)
        {
            failed = true;
            lastFrame = -1;
            RestoreAll();
            Debug.LogWarning("[ShipbreakerVr] Target readout depth stopped; normal HUD retained. " + error);
        }
    }

    private static void Find(Canvas root)
    {
        RestoreAll();
        panels.Clear();
        canvas = root;
        info = root.GetComponentInChildren<ObjectInfoUIController>(true);
        if (!info) return;
        hookOf ??= AccessTools.FieldRefAccess<ObjectInfoUIController, GrapplingHook>("mGrapplingHook");
        interactionOf ??= AccessTools.FieldRefAccess<ObjectInfoUIController, InteractionController>("mInteractController");
        var centre = info.transform.parent;
        foreach (var item in new[] { info.transform, centre.Find("Distance Counter"), centre.Find("PRF_HUD_InteractionUIController") })
            if (item is RectTransform rect) panels.Add(new Panel { Rect = rect });
    }

    private static void RestoreAll() { foreach (var panel in panels) panel.Restore(); }

    private static Vector3 EyePoint()
    {
        var rect = (RectTransform)canvas.transform;
        return rect.TransformPoint(rect.rect.center) - rect.forward * HudDistance;
    }

    private static void UpdateDistance()
    {
        if (!TryGetTarget(out var target)) return; // Keep the last depth while the text fades.
        var wanted = Mathf.Clamp(Vector3.Distance(EyePoint(), target), Nearest, Furthest);
        var now = Time.unscaledTime;
        var fresh = now - lastTargetTime > .3f;
        lastTargetTime = now;
        distance = fresh ? wanted : ViewGeometry.ApproachDepth(distance, wanted, Time.unscaledDeltaTime);
        var next = distance / HudDistance;
        if (fresh || Mathf.Abs(next - ratio) > ratio * .01f) ratio = next;
    }

    private static bool TryGetTarget(out Vector3 point)
    {
        var hook = hookOf(info);
        var part = info.GetCurrentStructurePart();
        if (hook && hook.GrappledRigidbody)
        {
            point = hook.GrappledRigidbody.transform.TransformPoint(hook.GrappledRigidbodyLocalHitPoint);
            return true;
        }
        var interaction = interactionOf(info);
        if (interaction && interaction.CurrentInteractable)
        {
            point = interaction.CurrentInteractable.transform.position;
            return true;
        }
        if (hook && hook.HitTransform && (!part || hook.HitStructurePart == part))
        {
            point = hook.HitPoint;
            return true;
        }
        if (part)
        {
            point = VirtualRigidbody.WorldCenterOfMass(part.EntityBlueprintComponent);
            if (point == Vector3.zero) point = part.transform.position;
            return true;
        }
        point = Vector3.zero;
        return false;
    }
}
