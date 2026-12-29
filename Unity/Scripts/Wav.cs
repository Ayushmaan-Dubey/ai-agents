using System;

// Reads the sound files that the Mac's built-in voice makes (16-bit, one channel).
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

    static string Tag(byte[] file, int at) { return System.Text.Encoding.ASCII.GetString(file, at, 4); }
}
