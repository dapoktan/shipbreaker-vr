using System;
using ShipbreakerVr.Tracking;
using UnityEngine;

internal static class ViewFocusChecks
{
    private static Quaternion Rotation(Vector3 axis, float degrees)
    {
        var half = degrees * Math.PI / 360;
        var sin = (float)Math.Sin(half);
        return new Quaternion(axis.x * sin, axis.y * sin, axis.z * sin, (float)Math.Cos(half));
    }
    private static bool Near(Vector3 a, Vector3 b) => (a - b).magnitude < .001f;
    private static bool Same(Quaternion a, Quaternion b) => Near(a * Vector3.up, b * Vector3.up) && Near(a * Vector3.forward, b * Vector3.forward);

    internal static void Run(Action<bool, string> check)
    {
        var body = Rotation(new Vector3(.6f, 0, .8f), 77);
        var heads = new[] { Rotation(Vector3.up, 0), Rotation(Vector3.up, 90), Rotation(Vector3.up, 180), Rotation(Vector3.right, 60), Rotation(new Vector3(.48f, .6f, .64f), 130) };
        var rest = new Vector3(.155f, -.578f, .496f);
        var eye = new Vector3(120, 30, -45);
        foreach (var head in heads)
        {
            foreach (var axis in new[] { Vector3.up, Vector3.right, Vector3.forward })
            {
                var step = Rotation(axis, 12);
                check(Same(body * ViewGeometry.About(step, head) * head, body * head * step), "Turning rotates the view about the view's own axes at any head angle");
            }
            var turn = ViewGeometry.About(head, body);
            check(Near(ViewGeometry.Swing(eye + body * rest, eye, turn), eye + body * head * rest), "Carried object keeps its place in the view");
            check(Same(turn * body, body * head), "Carried object keeps its angle in the view");
        }

        var label = new Vector3(40, -380, 12);
        var labelEye = new Vector3(3, -20, -1500);
        var moved = ViewGeometry.AwayFromEye(label, labelEye, 8);
        check(((moved - labelEye).normalized - (label - labelEye).normalized).magnitude < .0001f, "Depth placement keeps the label's bearing");
        check(Math.Abs((moved - labelEye).magnitude / (label - labelEye).magnitude - 8) < .001f, "Depth placement scales the label's distance");
        var depth = 1.3f;
        for (var i = 0; i < 90; i++) depth = ViewGeometry.ApproachDepth(depth, 12, 1f / 90);
        check(Math.Abs(depth - 12) < .3f, "Label depth settles within a second");

        var edge = new PolledActionEdge();
        edge.Sample(10, 1); check(edge.Held && !edge.Pressed, "Input held when a tutorial step starts is not a new press");
        edge.Sample(11, 0); check(!edge.Held && edge.Released, "Release edge is reported");
        edge.Sample(12, 0); check(!edge.Released, "Release lasts one frame");
        edge.Sample(13, .5f); check(edge.Pressed && edge.Value == .5f, "Press edge is reported with its value");
        check(!edge.NeedsSample(13) && edge.NeedsSample(14), "An action is sampled once per frame");
        edge.Sample(14, 1); check(edge.Held && !edge.Pressed, "Press lasts one frame");
        edge.Sample(50, 0); check(edge.Released, "Release during a polling gap is reported");
        edge.Sample(90, 1); check(edge.Held && !edge.Pressed, "Press during a polling gap is not a new press");
    }
}
