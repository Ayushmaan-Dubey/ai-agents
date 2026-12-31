using System;

// Works out where your head will be a tiny moment from now, so the view doesn't trail behind it.
// AirPods send about 50 angles a second, and each one is already a little old when it arrives.
// - It measures how fast your head is turning from the last few angles.
// - It carries that turn forward by a few hundredths of a second.
// - When your head is nearly still it doesn't guess at all, so the view can't shake.
// No Unity code in here, so it can be tested without Unity and used from any thread.
public class HeadPredictor
{
    public const double LongestGuess = 0.09;  // never guess further ahead than this, in seconds
    const double StillSpeed = 4, FullSpeed = 14; // degrees per second: no guess below, full guess above
    const int Keep = 3;

    readonly double[][] q = new double[Keep][];
    readonly double[] t = new double[Keep];
    int have;
    double beat = 0.02;                       // the usual time between angles
    double[] spin = new double[3];            // radians per second, around the room's axes

    readonly object locker = new object();

    // turn = a Unity rotation (x, y, z, w). now = seconds on any steady clock.
    public void Add(double[] turn, double now)
    {
        lock (locker)
        {
            if (have > 0 && now - t[0] > 0.25) have = 0;       // the AirPods paused, so start again

            // Bluetooth delivers in uneven clumps. This evens the times out.
            double when = now;
            if (have > 0)
            {
                double expected = t[0] + beat;
                double off = now - expected;
                if (Math.Abs(off) < 0.06) { when = expected + off * 0.15; beat = Math.Max(0.008, Math.Min(0.05, beat + off * 0.01)); }
            }
            if (have > 0 && when <= t[0]) when = t[0] + 0.002;

            for (int i = Keep - 1; i > 0; i--) { q[i] = q[i - 1]; t[i] = t[i - 1]; }
            q[0] = (double[])turn.Clone();
            t[0] = when;
            if (have < Keep) have++;

            if (have < Keep) { spin = new double[3]; return; }
            double[] moved = ToSpin(Multiply(q[0], Inverse(q[Keep - 1])));
            double time = Math.Max(0.01, t[0] - t[Keep - 1]);
            for (int i = 0; i < 3; i++) spin[i] = moved[i] / time;
            // Slowing down? Then use the newest speed, and expect it to keep dropping. Stops the view swinging past.
            double newer = Length(ToSpin(Multiply(q[0], Inverse(q[1])))) / Math.Max(0.005, t[0] - t[1]);
            double older = Length(ToSpin(Multiply(q[1], Inverse(q[2])))) / Math.Max(0.005, t[1] - t[2]);
            if (newer < older && Length(spin) > 1e-6)
            {
                double slower = Math.Max(0, newer - (older - newer)) / Length(spin);
                for (int i = 0; i < 3; i++) spin[i] *= Math.Min(1, slower);
            }
            double speed = Length(spin) * 180 / Math.PI;
            double trust = Math.Max(0, Math.Min(1, (speed - StillSpeed) / (FullSpeed - StillSpeed)));
            if (speed > 900) trust = 0;                        // nobody turns that fast, so it's a glitch
            for (int i = 0; i < 3; i++) spin[i] *= trust;
        }
    }

    // The newest angle, how fast it's turning, and how old it is.
    public bool Newest(double now, out double[] turn, out double[] speed, out double age)
    {
        lock (locker)
        {
            turn = have > 0 ? q[0] : new double[] { 0, 0, 0, 1 };
            speed = (double[])spin.Clone();
            age = have > 0 ? Math.Max(0, now - t[0]) : 0;
            return have > 0;
        }
    }

    // Where the head should be this many seconds after now.
    public double[] At(double now, double ahead)
    {
        Newest(now, out double[] turn, out double[] speed, out double age);
        return Carry(turn, speed, Math.Min(LongestGuess, age + ahead));
    }

    // ---------------- rotation maths ----------------

    public static double[] Carry(double[] turn, double[] speed, double seconds)
    {
        double x = speed[0] * seconds, y = speed[1] * seconds, z = speed[2] * seconds;
        double angle = Math.Sqrt(x * x + y * y + z * z);
        if (angle < 1e-9) return turn;
        double s = Math.Sin(angle / 2) / angle;
        return Multiply(new[] { x * s, y * s, z * s, Math.Cos(angle / 2) }, turn);
    }

    public static double[] Multiply(double[] a, double[] b)
    {
        return new[]
        {
            a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1],
            a[3] * b[1] + a[1] * b[3] + a[2] * b[0] - a[0] * b[2],
            a[3] * b[2] + a[2] * b[3] + a[0] * b[1] - a[1] * b[0],
            a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2]
        };
    }

    public static double[] Inverse(double[] a) { return new[] { -a[0], -a[1], -a[2], a[3] }; }

    static double[] ToSpin(double[] a)
    {
        double sign = a[3] < 0 ? -1 : 1;                       // take the short way round
        double s = Math.Sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2]);
        if (s < 1e-9) return new double[3];
        double k = 2 * Math.Atan2(s, a[3] * sign) / s * sign;
        return new[] { a[0] * k, a[1] * k, a[2] * k };
    }

    static double Length(double[] v) { return Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]); }

    // Same as Unity's Quaternion.Euler(pitch, yaw, roll), in degrees.
    public static double[] FromAngles(double pitch, double yaw, double roll)
    {
        double k = Math.PI / 360;
        double[] x = { Math.Sin(pitch * k), 0, 0, Math.Cos(pitch * k) };
        double[] y = { 0, Math.Sin(yaw * k), 0, Math.Cos(yaw * k) };
        double[] z = { 0, 0, Math.Sin(roll * k), Math.Cos(roll * k) };
        return Multiply(Multiply(y, x), z);
    }
}
