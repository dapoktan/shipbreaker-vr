using System;

namespace ShipbreakerVr.Tracking;

/// <summary>Press/release edges for an action that is polled at most once per frame, and not every frame.</summary>
public sealed class PolledActionEdge
{
    private int frame = -1;
    public float Value { get; private set; }
    public bool Held { get; private set; }
    public bool Pressed { get; private set; }
    public bool Released { get; private set; }

    public bool NeedsSample(int currentFrame) => frame != currentFrame;

    public void Sample(int currentFrame, float value)
    {
        var held = Math.Abs(value) > .001f;
        // After a polling gap an already-held input is not a new press, but a
        // release that happened during the gap must still be reported.
        var contiguous = frame >= 0 && frame == currentFrame - 1;
        Pressed = held && !Held && contiguous;
        Released = !held && Held;
        Held = held;
        Value = value;
        frame = currentFrame;
    }
}
