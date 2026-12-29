using System;

// Reads and writes simple sound files (16-bit, one channel).
public static class Wav
{
    public static float[] Read(byte[] file, out int rate)
    {
        rate = 0;
        if (file == null || file.Length < 44 || Tag(file, 0) != "RIFF" || Tag(file, 8) != "WAVE") return null;
        int at = 12;
        while (at + 8 <= file.Length)
        {
            string name = Tag(file, at);
            int size = BitConverter.ToInt32(file, at + 4);
            int start = at + 8;
            if (size < 0 || start + size > file.Length) size = file.Length - start;
            if (name == "fmt ")
            {
                if (BitConverter.ToInt16(file, start + 2) != 1 || BitConverter.ToInt16(file, start + 14) != 16) return null;
                rate = BitConverter.ToInt32(file, start + 4);
            }
            else if (name == "data")
            {
                if (rate == 0) return null;
                var sound = new float[size / 2];
                for (int i = 0; i < sound.Length; i++) sound[i] = BitConverter.ToInt16(file, start + i * 2) / 32768f;
                return sound;
            }
            at = start + size + (size & 1);
        }
        return null;
    }

    // Saves a recording, so the Mac can turn it into text.
    public static byte[] Write(float[] sound, int rate)
    {
        var file = new byte[44 + sound.Length * 2];
        void Tagged(int at, string s) { for (int i = 0; i < 4; i++) file[at + i] = (byte)s[i]; }
        void Number(int at, int v) { BitConverter.GetBytes(v).CopyTo(file, at); }
        Tagged(0, "RIFF"); Number(4, 36 + sound.Length * 2); Tagged(8, "WAVE");
        Tagged(12, "fmt "); Number(16, 16); file[20] = 1; file[22] = 1;
        Number(24, rate); Number(28, rate * 2); file[32] = 2; file[34] = 16;
        Tagged(36, "data"); Number(40, sound.Length * 2);
        for (int i = 0; i < sound.Length; i++)
        {
            short v = (short)(Math.Max(-1f, Math.Min(1f, sound[i])) * 32767f);
            file[44 + i * 2] = (byte)v; file[45 + i * 2] = (byte)(v >> 8);
        }
        return file;
    }

    static string Tag(byte[] file, int at) { return System.Text.Encoding.ASCII.GetString(file, at, 4); }
}
