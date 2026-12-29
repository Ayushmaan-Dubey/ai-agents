using System.Collections.Generic;

// Tells a nod (yes) and a head shake (no) apart from just looking around.
// Looking around is one smooth move. A nod or shake quickly goes back and forth.
// It counts "swings": down-up-down is 3 swings.
public class NodDetector
{
    public enum Answer { None, Yes, No }

    public float windowSeconds = 1.6f; // the whole gesture must fit in this time
    public int swingsNeeded = 3;
    public float nodDegrees = 6f;      // smallest up/down swing that counts
    public float shakeDegrees = 8f;    // smallest left/right swing that counts

    struct Sample { public float time, yaw, pitch; }

    // Follows one direction of movement and notices each time it turns back.
    class Axis
    {
        public readonly List<float> swings = new List<float>(); // when each swing happened
        float extreme;
        int direction; // +1 going up, -1 going down, 0 not moving yet

        public void Reset(float value) { swings.Clear(); extreme = value; direction = 0; }

        public void Feed(float value, float time, float smallest, float window)
        {
            float moved = value - extreme;
            if (direction == 0)
            {
                if (moved >= smallest || moved <= -smallest) Swing(value, time, moved > 0f ? 1 : -1);
            }
            else if (moved * direction > 0f) extreme = value; // still going the same way
            else if (moved * direction <= -smallest) Swing(value, time, -direction);

            while (swings.Count > 0 && time - swings[0] > window) swings.RemoveAt(0);
        }

        void Swing(float value, float time, int newDirection)
        {
            swings.Add(time);
            extreme = value;
            direction = newDirection;
        }
    }

    readonly Axis upDown = new Axis(), leftRight = new Axis();
    readonly List<Sample> recent = new List<Sample>();
    bool started;
    float lastYaw, smoothYaw;

    // How far along the current gesture is, for showing on screen.
    public int Progress
    {
        get { return upDown.swings.Count > leftRight.swings.Count ? upDown.swings.Count : leftRight.swings.Count; }
    }

    public void Reset() { started = false; recent.Clear(); upDown.swings.Clear(); leftRight.swings.Clear(); }

    // Call once per frame with the head angles in degrees.
    public Answer Feed(float time, float yaw, float pitch)
    {
        if (!started)
        {
            started = true;
            lastYaw = yaw;
            smoothYaw = yaw;
            upDown.Reset(pitch);
            leftRight.Reset(yaw);
        }
        // Yaw jumps from 180 to -180 behind you. Undo that jump.
        float step = yaw - lastYaw;
        while (step > 180f) step -= 360f;
        while (step < -180f) step += 360f;
        lastYaw = yaw;
        smoothYaw += step;

        recent.Add(new Sample { time = time, yaw = smoothYaw, pitch = pitch });
        while (recent.Count > 0 && time - recent[0].time > windowSeconds) recent.RemoveAt(0);

        upDown.Feed(pitch, time, nodDegrees, windowSeconds);
        leftRight.Feed(smoothYaw, time, shakeDegrees, windowSeconds);

        bool nod = upDown.swings.Count >= swingsNeeded;
        bool shake = leftRight.swings.Count >= swingsNeeded;
        if (!nod && !shake) return Answer.None;

        // The head must move mostly one way. Rolling it around in a circle doesn't count.
        float yawLow = float.MaxValue, yawHigh = float.MinValue, pitchLow = float.MaxValue, pitchHigh = float.MinValue;
        foreach (Sample s in recent)
        {
            if (s.yaw < yawLow) yawLow = s.yaw;
            if (s.yaw > yawHigh) yawHigh = s.yaw;
            if (s.pitch < pitchLow) pitchLow = s.pitch;
            if (s.pitch > pitchHigh) pitchHigh = s.pitch;
        }
        float yawRange = yawHigh - yawLow, pitchRange = pitchHigh - pitchLow;

        if (nod && pitchRange > yawRange * 1.4f) { Reset(); return Answer.Yes; }
        if (shake && yawRange > pitchRange * 1.4f) { Reset(); return Answer.No; }
        return Answer.None;
    }
}
