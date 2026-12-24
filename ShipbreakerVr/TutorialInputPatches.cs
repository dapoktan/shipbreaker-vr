using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BBI.Unity.Game;
using HarmonyLib;
using InControl;
using ShipbreakerVr.Tracking;
using UnityEngine;
using Action = BBI.Unity.Game.GameplayActions.GameplayActionSet;
using ActionId = BBI.Unity.Game.LynxControls.ActionSetAndId;

namespace ShipbreakerVr;

// Tutorial objectives poll raw PlayerActions. Movement and grapple input is substituted inside
// the thruster, rotation and grapple code, so those actions stay idle in motion mode and the
// steps never complete. Give only the tutorial's reads the same values gameplay receives.
internal static class TutorialInputPatches
{
    // Every other tutorial action already arrives through the virtual gamepad.
    private static readonly Dictionary<Action, Func<LynxControls, float>> sources = new Dictionary<Action, Func<LynxControls, float>>
    {
        { Action.ThrustMoveForward, c => Axis(c, Action.ThrustMoveBackForwardComposite, 1f) },
        { Action.ThrustMoveBackward, c => Axis(c, Action.ThrustMoveBackForwardComposite, -1f) },
        { Action.ThrustMoveRight, c => Axis(c, Action.ThrustMoveLeftRightComposite, 1f) },
        { Action.ThrustMoveLeft, c => Axis(c, Action.ThrustMoveLeftRightComposite, -1f) },
        { Action.ThrustMoveUp, c => Axis(c, Action.ThrustMoveUpDownComposite, 1f) },
        { Action.ThrustMoveDown, c => Axis(c, Action.ThrustMoveUpDownComposite, -1f) },
        { Action.RollBodyLeft, c => Movement(c, Action.RollBodyLeft) },
        { Action.RollBodyRight, c => Movement(c, Action.RollBodyRight) },
        { Action.ThrustBrakeLeft, c => Movement(c, Action.ThrustBrakeLeft) },
        { Action.ThrustBrakeRight, c => Movement(c, Action.ThrustBrakeRight) },
        { Action.GrappleFire, c => Grapple(c, Action.GrappleFire) },
        { Action.RetractionModifier, c => Grapple(c, Action.RetractionModifier) },
    };
    private static readonly Dictionary<Action, PolledActionEdge> states = new Dictionary<Action, PolledActionEdge>();
    private static bool failed;

    internal static void Install(Harmony harmony) =>
        VrView.Transpile(harmony, typeof(UpdateControlActionObjectiveProgressSystem), "OnUpdate", typeof(TutorialInputPatches), nameof(Transpiler));

    private static float Axis(LynxControls controls, Action composite, float sign) =>
        Math.Max(0f, VrMovementControls.OneAxis(controls, ActionId.FromEnum(composite)) * sign);
    private static float Movement(LynxControls controls, Action action) =>
        VrMovementControls.Pressed(controls, ActionId.FromEnum(action)) ? 1f : 0f;
    private static float Grapple(LynxControls controls, Action action) =>
        VrGrappleControls.IsPressed(controls, ActionId.FromEnum(action)) ? 1f : 0f;

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        var replaced = new List<string>();
        foreach (var instruction in code)
        {
            if (!(instruction.operand is MethodInfo method) || method.DeclaringType == null ||
                !method.DeclaringType.IsAssignableFrom(typeof(PlayerAction))) continue;
            string replacement = null;
            if (method.Name == "get_IsPressed") replacement = nameof(IsPressed);
            else if (method.Name == "get_Value") replacement = nameof(Value);
            else if (method.Name == "get_WasPressed") replacement = nameof(WasPressed);
            else if (method.Name == "get_WasReleased") replacement = nameof(WasReleased);
            if (replacement == null) continue;
            instruction.opcode = OpCodes.Call;
            instruction.operand = AccessTools.Method(typeof(TutorialInputPatches), replacement);
            replaced.Add(replacement);
        }
        if (replaced.Count != 4 || new HashSet<string>(replaced).Count != 4)
            throw new InvalidOperationException("Tutorial input hook changed: " + string.Join(",", replaced));
        return code;
    }

    private static bool IsPressed(PlayerAction action) => Read(action)?.Held ?? action.IsPressed;
    private static float Value(PlayerAction action) => Read(action)?.Value ?? action.Value;
    private static bool WasPressed(PlayerAction action) => Read(action)?.Pressed ?? action.WasPressed;
    private static bool WasReleased(PlayerAction action) => Read(action)?.Released ?? action.WasReleased;

    private static PolledActionEdge Read(PlayerAction action)
    {
        if (failed || !VrInputMode.MotionActive) return null;
        try
        {
            var controls = LynxControls.Instance;
            foreach (var source in sources)
            {
                if (controls.TryGetLoadedPlayerAction(ActionId.FromEnum(source.Key)) != action) continue;
                if (!states.TryGetValue(source.Key, out var state)) states.Add(source.Key, state = new PolledActionEdge());
                if (state.NeedsSample(Time.frameCount)) state.Sample(Time.frameCount, source.Value(controls));
                return state;
            }
        }
        catch (Exception error)
        {
            failed = true;
            Debug.LogError("[ShipbreakerVr] Tutorial VR input stopped; native input retained. " + error);
        }
        return null;
    }
}
