using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace ShipbreakerVr;

// The rig follows the suit body and the headset turns the view on top of it. Native code
// reads the body, so features that should follow the player's eyes ask here instead.
internal static class VrView
{
    /// <summary>The headset view while motion controllers drive the game, otherwise null.</summary>
    internal static Transform MotionHead
    {
        get
        {
            if (!VrInputMode.MotionActive) return null;
            var view = VrCamera.ViewCamera;
            return view && view.isActiveAndEnabled ? view.transform : null;
        }
    }

    /// <summary>Installs one self-contained feature. A changed game method disables only that feature.</summary>
    internal static void InstallOptional(string name, Action<Harmony> patch)
    {
        var harmony = new Harmony("ShipbreakerVr." + name);
        try
        {
            patch(harmony);
            Debug.Log($"[ShipbreakerVr] Optional {name} initialized.");
        }
        catch (Exception error)
        {
            try { harmony.UnpatchSelf(); }
            catch (Exception cleanup) { Debug.LogWarning($"[ShipbreakerVr] Optional {name} cleanup: {cleanup}"); }
            Debug.LogWarning($"[ShipbreakerVr] {name} unavailable; native behaviour retained. {error}");
        }
    }

    internal static void Transpile(Harmony harmony, Type type, string method, Type owner, string transpiler)
    {
        var target = AccessTools.Method(type, method) ?? throw new MissingMethodException(type.Name, method);
        // Last: some targets are also rewritten by this mod's core patches.
        harmony.Patch(target, transpiler: new HarmonyMethod(owner, transpiler) { priority = Priority.Last });
    }

    /// <summary>Replaces every use of a method or field, refusing to patch if the number of uses changed.</summary>
    internal static List<CodeInstruction> Redirect(IEnumerable<CodeInstruction> instructions, MemberInfo from, MethodInfo to, int expected)
    {
        if (from == null || to == null) throw new MissingMemberException("View redirect target is missing.");
        var code = new List<CodeInstruction>(instructions);
        var count = 0;
        foreach (var instruction in code)
        {
            if (!Equals(instruction.operand, from)) continue;
            instruction.opcode = OpCodes.Call;
            instruction.operand = to;
            count++;
        }
        if (count != expected) throw new InvalidOperationException($"View hook changed: {to.Name}, expected {expected}, found {count}.");
        return code;
    }
}
