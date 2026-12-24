using System;
using System.Collections.Generic;
using BBI;
using BBI.Unity.Game;
using BepInEx.Configuration;
using HarmonyLib;
using ShipbreakerVr.Tracking;
using UnityEngine;

namespace ShipbreakerVr;

// Native thrust, turning, roll and push-off use the suit body's axes. After turning in real life
// those no longer match what the player sees, which skews every control until recentring.
// Couch/gamepad play deliberately keeps body-relative steering.
internal static class ViewRelativeMovementPatches
{
    private static ConfigEntry<bool> enabledSetting;
    private static Func<ThrustController, Transform> nativeFrame;
    private static AccessTools.FieldRef<ThrustController, Transform> steering;

    internal static void Configure(ConfigFile config) => enabledSetting = config.Bind("Movement", "HeadRelative", true,
        "Thrust, turn, roll and push-off follow the headset's facing instead of the suit body, so turning in real life never skews the controls. Motion controllers only.");

    internal static void Install(Harmony harmony)
    {
        var frame = AccessTools.PropertyGetter(typeof(ThrustController), "OrientationTransform") ?? throw new MissingMethodException("ThrustController.OrientationTransform");
        nativeFrame = (Func<ThrustController, Transform>)Delegate.CreateDelegate(typeof(Func<ThrustController, Transform>), frame);
        steering = AccessTools.FieldRefAccess<ThrustController, Transform>("mSteeringOrientationTransform");
        VrView.Transpile(harmony, typeof(ThrustController), "Update", typeof(ViewRelativeMovementPatches), nameof(ThrustTranspiler));
        VrView.Transpile(harmony, typeof(OrientationController), "HandleAxisRotation", typeof(ViewRelativeMovementPatches), nameof(RotationTranspiler));
        VrView.Transpile(harmony, typeof(PushOff), "GetPushInfo", typeof(ViewRelativeMovementPatches), nameof(PushTranspiler));
    }

    private static IEnumerable<CodeInstruction> ThrustTranspiler(IEnumerable<CodeInstruction> code) => VrView.Redirect(code,
        AccessTools.PropertyGetter(typeof(ThrustController), "OrientationTransform"), AccessTools.Method(typeof(ViewRelativeMovementPatches), nameof(ThrustFrame)), 3);
    private static IEnumerable<CodeInstruction> RotationTranspiler(IEnumerable<CodeInstruction> code) => VrView.Redirect(code,
        AccessTools.Method(typeof(Quaternion), "Euler", new[] { typeof(Vector3) }), AccessTools.Method(typeof(ViewRelativeMovementPatches), nameof(Turn)), 3);
    private static IEnumerable<CodeInstruction> PushTranspiler(IEnumerable<CodeInstruction> code) => VrView.Redirect(code,
        AccessTools.PropertyGetter(typeof(LynxCameraController), "MainCameraTransform"), AccessTools.Method(typeof(ViewRelativeMovementPatches), nameof(PushFrame)), 3);

    private static Transform Head => enabledSetting.Value ? VrView.MotionHead : null;

    private static Transform ThrustFrame(ThrustController self)
    {
        // While steering a held thruster the game thrusts along that object; leave it alone.
        var head = steering(self) ? null : Head;
        return head ? head : nativeFrame(self);
    }

    private static Transform PushFrame()
    {
        var head = Head;
        return head ? head : LynxCameraController.MainCameraTransform;
    }

    private static Quaternion Turn(Vector3 euler)
    {
        var step = Quaternion.Euler(euler);
        var head = Head;
        // The view is a child of the body rig, so its local rotation is the headset's turn from the body.
        return head ? ViewGeometry.About(step, head.localRotation) : step;
    }
}
