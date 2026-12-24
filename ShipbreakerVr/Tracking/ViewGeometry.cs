using System;
using UnityEngine;

namespace ShipbreakerVr.Tracking;

/// <summary>Managed-only maths for keeping gameplay aligned with a headset turned away from the suit body.</summary>
public static class ViewGeometry
{
    /// <summary>Re-expresses a rotation about one frame's axes as the same rotation about <paramref name="frame"/>'s axes.</summary>
    public static Quaternion About(Quaternion step, Quaternion frame) =>
        frame * step * new Quaternion(-frame.x, -frame.y, -frame.z, frame.w);

    /// <summary>Swings a world point about the eyes.</summary>
    public static Vector3 Swing(Vector3 point, Vector3 eye, Quaternion turn) => eye + turn * (point - eye);

    /// <summary>Moves a point along its line of sight, so its bearing from the eye is unchanged.</summary>
    public static Vector3 AwayFromEye(Vector3 position, Vector3 eye, float scale) => eye + (position - eye) * scale;

    /// <summary>Smooths a depth in convergence terms (1/distance), which is what the eyes notice.</summary>
    public static float ApproachDepth(float from, float to, float seconds)
    {
        var blend = 1f - (float)Math.Exp(-10f * seconds);
        return 1f / (1f / from + (1f / to - 1f / from) * blend);
    }
}
