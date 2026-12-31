using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

// Talks to speak.py, the small helper that makes the Advisor's natural voice on this Mac.
// If the helper isn't installed or breaks, the Advisor falls back to the Mac's built-in voice.
// No Unity code in here, so it can be tested without Unity.
public class NaturalVoice
{
    public static string Folder
    { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/advisor-voice"); } }

    public volatile bool Working;        // the helper is running (it may still be loading)
    public volatile bool Loaded;
    public volatile string Problem = "";
    public volatile string Speaker = ""; // "bluetooth" or "other". Empty = not known yet

    readonly Process helper;
    readonly object gate = new object();
    readonly Dictionary<int, bool> finished = new Dictionary<int, bool>(); // true = the sound file is there
    int lastId;
    double worked, made;

    // How long it takes to make 1 second of speech.
    public double Slowness { get { lock (gate) return made > 0 ? worked / made : 0; } }

    public NaturalVoice(string python, string script, string voice, float speed)
    {
        if (!File.Exists(python) || !File.Exists(script)) { Problem = "not installed"; return; }
        try
        {
            var how = new ProcessStartInfo(python)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true };
            how.ArgumentList.Add(script);
            how.ArgumentList.Add(voice);
            how.ArgumentList.Add(speed.ToString(System.Globalization.CultureInfo.InvariantCulture));
            helper = Process.Start(how);
            Working = true;
            new Thread(Listen) { IsBackground = true, Name = "Advisor voice" }.Start();
        }
        catch (Exception e) { Problem = e.Message; }
    }

    void Listen()
    {
        try
        {
            string line;
            while ((line = helper.StandardOutput.ReadLine()) != null)
            {
                string[] part = line.Split('\t');
                if (part[0] == "ready") Loaded = true;
                else if (part[0] == "speaker" && part.Length > 1) Speaker = part[1];
                else if (part.Length > 2 && (part[0] == "done" || part[0] == "failed") && int.TryParse(part[1], out int id))
                    lock (gate)
                    {
                        finished[id] = part[0] == "done";
                        if (part[0] == "failed") Problem = part[2];
                        else if (part.Length > 3) { worked += Number(part[2]); made += Number(part[3]); }
                    }
            }
        }
        catch { }
        if (Problem.Length == 0) Problem = "it stopped";
        Working = false;
    }

    static double Number(string s)
    { return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) ? d : 0; }

    void Tell(string line)
    {
        try
        {
            byte[] b = Encoding.UTF8.GetBytes(line + "\n");
            helper.StandardInput.BaseStream.Write(b, 0, b.Length);
            helper.StandardInput.BaseStream.Flush();
        }
        catch { Working = false; }
    }

    static string Clean(string s) { return s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '); }

    // Starts making a sentence. Use the number you get back to ask if it's done.
    public int Make(string words, string path)
    {
        int id = ++lastId;
        Tell("make\t" + id + "\t" + path + "\t" + Clean(words));
        return id;
    }

    // Makes these first, because she's saying them right now.
    public void Hurry(List<int> ids)
    {
        Tell("calm");
        foreach (int id in ids) Tell("hurry\t" + id);
    }

    public bool Finished(int id, out bool worked)
    {
        lock (gate) return finished.TryGetValue(id, out worked);
    }

    public void Stop()
    {
        if (helper == null) return;
        try { helper.StandardInput.Close(); } catch { } // the helper quits when this closes
        try { if (!helper.WaitForExit(300)) helper.Kill(); } catch { }
        Working = false;
    }

    // Splits what she says into sentences, so she can start talking while the rest is still being made.
    // Very short ones stay with the next one, because they sound better together, unless we already have them.
    public static List<string> Sentences(string line, Func<string, bool> have)
    {
        var all = new List<string>();
        var now = new StringBuilder();
        for (int i = 0; i < line.Length; i++)
        {
            now.Append(line[i]);
            bool end = (line[i] == '.' || line[i] == '!' || line[i] == '?') && i + 1 < line.Length && line[i + 1] == ' ';
            if (!end) continue;
            string s = now.ToString().Trim();
            if (s.Length >= 30 || (all.Count == 0 && have(s))) { all.Add(s); now.Clear(); }
        }
        string rest = now.ToString().Trim();
        if (rest.Length > 0)
        {
            if (rest.Length < 12 && all.Count > 0 && !(all.Count == 1 && have(all[0]))) all[all.Count - 1] += " " + rest;
            else all.Add(rest);
        }
        return all;
    }
}
