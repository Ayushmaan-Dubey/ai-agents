using System;

// Works out the shape of the mouth for every moment of a sound, before it's played.
// It listens for how loud, how open, how wide and how round each sound is.
public class MouthTrack
{
    public const float Step = 0.01f; // one mouth shape every 10 milliseconds

    public float[] open, wide, round; // 0 to 1

    const int Window = 512;

    // CHANGED: new. The natural voice knows its own sounds, so it sends exact lip shapes. No guessing.
    public static MouthTrack Load(byte[] shapes)
    {
        int count = shapes.Length / 3;
        var t = new MouthTrack { open = new float[count], wide = new float[count], round = new float[count] };
        for (int i = 0; i < count; i++)
        {
            t.open[i] = shapes[i * 3] / 255f;
            t.wide[i] = shapes[i * 3 + 1] / 255f;
            t.round[i] = shapes[i * 3 + 2] / 255f;
        }
        return t;
    }

    // Guesses the lip shapes from the sound alone. Only used for the Mac's backup voice.
    public static MouthTrack Make(float[] sound, int rate)
    {
        int count = Math.Max(1, (int)(sound.Length / (rate * Step)) + 1);
        var loud = new float[count];
        var jaw = new float[count];
        var front = new float[count];
        var hiss = new float[count];
        var re = new float[Window];
        var im = new float[Window];

        for (int i = 0; i < count; i++)
        {
            int middle = (int)(i * Step * rate);
            double power = 0;
            for (int k = 0; k < Window; k++)
            {
                int at = middle - Window / 2 + k;
                float s = at >= 0 && at < sound.Length ? sound[at] : 0f;
                float w = 0.5f - 0.5f * (float)Math.Cos(2 * Math.PI * k / (Window - 1));
                re[k] = s * w; im[k] = 0f;
                power += re[k] * re[k];
            }
            loud[i] = (float)Math.Sqrt(power / Window);
            Spectrum(re, im);

            float murmur = Band(re, im, rate, 100, 450);
            float middleLow = Band(re, im, rate, 550, 1100);   // strong when the mouth is open
            float backSound = Band(re, im, rate, 600, 1300);   // strong for "oh" and "oo"
            float frontSound = Band(re, im, rate, 1700, 3000); // strong for "ee" and "eh"
            float air = Band(re, im, rate, 4000, 9000);        // strong for "s", "sh", "f"
            float all = murmur + middleLow + frontSound + air + 1e-12f;

            jaw[i] = Share(middleLow, murmur);
            front[i] = Share(frontSound * 4f, backSound);
            hiss[i] = air / all;
        }

        // Every voice is different, so everything is measured against this voice's own range.
        float normal = Math.Max(Rank(loud, 0.9f), 0.0001f);
        var spoken = new System.Collections.Generic.List<float>();
        var openness = new float[count];
        for (int i = 0; i < count; i++)
        {
            float level = Clamp((loud[i] / normal - 0.06f) / 0.5f) * (1f - Clamp((hiss[i] - 0.25f) / 0.35f));
            openness[i] = level * jaw[i];
            if (level > 0.6f) spoken.Add(front[i]);
        }
        float widest = Math.Max(Rank(openness, 0.92f), 0.0001f);
        var voices = spoken.Count > 0 ? spoken.ToArray() : new[] { 0f, 1f };
        float back = Rank(voices, 0.15f), middleOf = Rank(voices, 0.5f), ahead = Rank(voices, 0.85f);

        var track = new MouthTrack { open = new float[count], wide = new float[count], round = new float[count] };
        for (int i = 0; i < count; i++)
        {
            float level = Clamp((loud[i] / normal - 0.06f) / 0.5f);
            float air = Clamp((hiss[i] - 0.25f) / 0.35f);
            float voiced = level * (1f - air);
            float o = Clamp((openness[i] / widest - 0.05f) / 0.85f);
            track.open[i] = Math.Max((float)Math.Sqrt(o) * 0.95f, voiced * 0.08f);
            track.wide[i] = Math.Max((0.3f + 0.7f * track.open[i]) * voiced * Clamp((front[i] - middleOf) / (ahead - middleOf + 0.05f)), air * Clamp(loud[i] / normal * 4f) * 0.5f);
            // A wide-open "ah" isn't round, but "oh" and "oo" are.
            track.round[i] = voiced * Clamp((middleOf - front[i]) / (middleOf - back + 0.05f)) * (1f - 0.75f * track.open[i]);
        }
        track.open = Smooth(track.open); track.wide = Smooth(track.wide); track.round = Smooth(track.round);
        return track;
    }

    public static float At(float[] shape, float seconds)
    {
        float at = seconds / Step;
        int i = (int)Math.Floor(at);
        if (i < 0 || i + 1 >= shape.Length) return 0f;
        return shape[i] + (shape[i + 1] - shape[i]) * (at - i);
    }

    static float Rank(float[] v, float part)
    {
        var sorted = (float[])v.Clone();
        Array.Sort(sorted);
        return sorted[(int)((sorted.Length - 1) * part)];
    }

    static float Clamp(float v) { return v < 0f ? 0f : v > 1f ? 1f : v; }
    static float Share(float a, float b) { return a / (a + b + 1e-12f); }

    // Lips can't jump from shape to shape, so this blends each moment with its neighbours.
    static float[] Smooth(float[] v)
    {
        var o = new float[v.Length];
        float[] weight = { 1f, 2f, 3f, 2f, 1f };
        for (int i = 0; i < v.Length; i++)
        {
            float sum = 0f, total = 0f;
            for (int k = -2; k <= 2; k++)
            {
                if (i + k < 0 || i + k >= v.Length) continue;
                sum += v[i + k] * weight[k + 2]; total += weight[k + 2];
            }
            o[i] = sum / total;
        }
        return o;
    }

    static float Band(float[] re, float[] im, int rate, float from, float to)
    {
        int a = Math.Max(1, (int)(from * Window / rate)), b = Math.Min(Window / 2 - 1, (int)(to * Window / rate));
        float sum = 0f;
        for (int k = a; k <= b; k++) sum += re[k] * re[k] + im[k] * im[k];
        return sum;
    }

    // Splits a slice of sound into low and high notes (a standard FFT).
    static void Spectrum(float[] re, float[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { float t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2 * Math.PI / len;
            for (int k = 0; k < len / 2; k++)
            {
                float c = (float)Math.Cos(angle * k), s = (float)Math.Sin(angle * k);
                for (int i = k; i < n; i += len)
                {
                    int m = i + len / 2;
                    float x = re[m] * c - im[m] * s, y = re[m] * s + im[m] * c;
                    re[m] = re[i] - x; im[m] = im[i] - y;
                    re[i] += x; im[i] += y;
                }
            }
        }
    }
}
