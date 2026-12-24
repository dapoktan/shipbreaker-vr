using System;
using System.Collections.Generic;
using BBI.Unity.Game;
using BepInEx.Configuration;
using HarmonyLib;
using ShipbreakerVr.Tracking;
using UnityEngine;

namespace ShipbreakerVr;

// Terminals, pickups and grab points are found by searching a small window in the middle of the
// suit body's camera, so after turning in real life the thing in front of the player gave no
// prompt until recentring. Search from the view instead, and do the same for throws, "has the
// player seen this" triggers, head-locked HUD markers and the rest point of carried objects.
// The grapple keeps its hand aim (VrGrappleControls).
internal static class ViewFocusPatches
{
    private static ConfigEntry<bool> enabledSetting;
    private static AccessTools.FieldRef<GrabController, Camera> grabCamera;
    private static AccessTools.FieldRef<HandGrab, Transform> restPoint;
    private static AccessTools.FieldRef<HandGrab, Rigidbody> playerBody;
    private static Camera focus;
    private static Transform carryPoint;
    private static int copiedFrame = -1;

    internal static void Configure(ConfigFile config) => enabledSetting = config.Bind("Focus", "FollowsView", true,
        "Interact prompts, terminals, pickups, grab points, carried objects and HUD markers use where the headset is looking instead of where the suit body faces. Motion controllers only.");

    internal static void InstallGrab(Harmony harmony)
    {
        grabCamera = AccessTools.FieldRefAccess<GrabController, Camera>("m_PlayerCamera");
        Apply(harmony, typeof(GrabController), "UpdateClosestHitInfo", nameof(GrabPointTranspiler));
        Apply(harmony, typeof(GrabController), "StartInteractGrab", nameof(InteractGrabTranspiler));
        Apply(harmony, typeof(ThrowController), "GrabbedThrow", nameof(ThrowTranspiler));
        Apply(harmony, typeof(TrackIfSeen), "Update", nameof(SeenTranspiler));
    }

    internal static void InstallMarkers(Harmony harmony)
    {
        Apply(harmony, typeof(HUDMarker), "Update", nameof(MarkerTranspiler));
        Apply(harmony, typeof(ObjectHealthMarker), "CalculateMarker", nameof(MarkerTranspiler));
        Apply(harmony, typeof(ObjectHealthMarker), "ScaleMarker", nameof(MarkerScaleTranspiler));
        Apply(harmony, typeof(ScannerUIController), "HandleScanning", nameof(ScanMarkerTranspiler));
    }

    internal static void InstallCarry(Harmony harmony)
    {
        restPoint = AccessTools.FieldRefAccess<HandGrab, Transform>("m_RestingTargetTransform");
        playerBody = AccessTools.FieldRefAccess<HandGrab, Rigidbody>("mPlayerRigidbody");
        Apply(harmony, typeof(HandGrab), "UpdateConstraints", nameof(CarryTranspiler));
    }

    private static void Apply(Harmony harmony, Type type, string method, string transpiler) =>
        VrView.Transpile(harmony, type, method, typeof(ViewFocusPatches), transpiler);

    private static List<CodeInstruction> Swap(IEnumerable<CodeInstruction> code, int cameras, int transforms, string camera, string transform)
    {
        var output = VrView.Redirect(code, AccessTools.PropertyGetter(typeof(LynxCameraController), "MainCamera"), AccessTools.Method(typeof(ViewFocusPatches), camera), cameras);
        return VrView.Redirect(output, AccessTools.PropertyGetter(typeof(LynxCameraController), "MainCameraTransform"), AccessTools.Method(typeof(ViewFocusPatches), transform), transforms);
    }
    private static List<CodeInstruction> SwapGrabCamera(IEnumerable<CodeInstruction> code, int count) =>
        VrView.Redirect(code, AccessTools.Field(typeof(GrabController), "m_PlayerCamera"), AccessTools.Method(typeof(ViewFocusPatches), nameof(GrabCamera)), count);

    private static IEnumerable<CodeInstruction> GrabPointTranspiler(IEnumerable<CodeInstruction> code) => SwapGrabCamera(code, 6);
    private static IEnumerable<CodeInstruction> InteractGrabTranspiler(IEnumerable<CodeInstruction> code) => SwapGrabCamera(code, 2);
    private static IEnumerable<CodeInstruction> ThrowTranspiler(IEnumerable<CodeInstruction> code) => Swap(code, 0, 4, nameof(FocusCamera), nameof(FocusTransform));
    private static IEnumerable<CodeInstruction> SeenTranspiler(IEnumerable<CodeInstruction> code) => Swap(code, 2, 1, nameof(FocusCamera), nameof(FocusTransform));
    private static IEnumerable<CodeInstruction> MarkerTranspiler(IEnumerable<CodeInstruction> code) => Swap(code, 1, 2, nameof(MarkerCamera), nameof(MarkerTransform));
    private static IEnumerable<CodeInstruction> MarkerScaleTranspiler(IEnumerable<CodeInstruction> code) => Swap(code, 0, 2, nameof(MarkerCamera), nameof(MarkerTransform));
    private static IEnumerable<CodeInstruction> ScanMarkerTranspiler(IEnumerable<CodeInstruction> code) => Swap(code, 1, 0, nameof(MarkerCamera), nameof(MarkerTransform));
    private static IEnumerable<CodeInstruction> CarryTranspiler(IEnumerable<CodeInstruction> code)
    {
        var output = VrView.Redirect(code, AccessTools.PropertyGetter(typeof(HandGrab), "DesiredObjectPosition"), AccessTools.Method(typeof(ViewFocusPatches), nameof(CarryPosition)), 1);
        output = VrView.Redirect(output, AccessTools.PropertyGetter(typeof(HandGrab), "DesiredObjectVelocity"), AccessTools.Method(typeof(ViewFocusPatches), nameof(CarryVelocity)), 1);
        return VrView.Redirect(output, AccessTools.Field(typeof(HandGrab), "m_RestingTargetTransform"), AccessTools.Method(typeof(ViewFocusPatches), nameof(CarryPoint)), 2);
    }

    private static Camera GrabCamera(GrabController self)
    {
        var own = grabCamera(self);
        return own && own == LynxCameraController.MainCamera ? FocusCamera() : own;
    }
    private static Transform FocusTransform()
    {
        var camera = FocusCamera();
        return camera ? camera.transform : LynxCameraController.MainCameraTransform;
    }
    // Markers belong to the view only while the HUD they are drawn on is locked to it.
    private static Camera MarkerCamera() => VrHudCurve.HeadLocked ? FocusCamera() : LynxCameraController.MainCamera;
    private static Transform MarkerTransform()
    {
        var camera = MarkerCamera();
        return camera ? camera.transform : LynxCameraController.MainCameraTransform;
    }

    /// <summary>The native camera turned to face where the headset does. Used for queries only; never renders.</summary>
    internal static Camera FocusCamera()
    {
        var body = LynxCameraController.MainCamera;
        var head = enabledSetting.Value ? VrView.MotionHead : null;
        if (!body || !head) return body;
        if (!focus)
        {
            var holder = new GameObject("ShipbreakerVr view focus");
            UnityEngine.Object.DontDestroyOnLoad(holder);
            focus = holder.AddComponent<Camera>();
            focus.enabled = false;
            copiedFrame = -1;
        }
        if (copiedFrame != Time.frameCount)
        {
            copiedFrame = Time.frameCount;
            focus.CopyFrom(body); // Same lens, so the native search window keeps its size.
            focus.enabled = false;
            focus.stereoTargetEye = StereoTargetEyeMask.None;
            focus.targetTexture = null;
            focus.ResetWorldToCameraMatrix();
        }
        // The rig is only moved in LateUpdate; the body's own pose is current now.
        focus.transform.SetPositionAndRotation(body.transform.position, body.transform.rotation * head.localRotation);
        return focus;
    }

    private static Vector3 CarryPosition(HandGrab self) => CarryPoint(self).position;
    private static Vector3 CarryVelocity(HandGrab self) => playerBody(self).GetPointVelocity(CarryPosition(self));

    // Only the pull on loose objects uses this. Holding walls or heavy pieces moves the player
    // towards the grab point instead, and hand/tool animation still uses the native rest point.
    private static Transform CarryPoint(HandGrab self)
    {
        var rest = restPoint(self);
        var head = enabledSetting.Value ? VrView.MotionHead : null;
        var body = LynxCameraController.MainCameraTransform;
        if (!rest || !head || !body) return rest;
        if (!carryPoint)
        {
            var holder = new GameObject("ShipbreakerVr carry point");
            UnityEngine.Object.DontDestroyOnLoad(holder);
            carryPoint = holder.transform;
        }
        var turn = ViewGeometry.About(head.localRotation, body.rotation);
        carryPoint.SetPositionAndRotation(ViewGeometry.Swing(rest.position, body.position, turn), turn * rest.rotation);
        return carryPoint;
    }
}
