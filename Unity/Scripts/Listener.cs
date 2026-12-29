using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

// Hold a button, talk, let go. Your words come out as text.
//
//   Right bumper (RB) on the controller, or V on the keyboard
//
// It records from your Mac's own mic, because using the AirPods mic makes AirPods sound worse.
// The Mac turns it into text by itself with a free tool called yap: brew install yap
// The recording never leaves your Mac, and it's deleted right away.
public class Listener : MonoBehaviour
{
    public string microphone = "";        // empty = your Mac's own mic
    public string language = "en-US";
    public string[] yapPlaces = { "/opt/homebrew/bin/yap", "/usr/local/bin/yap" };

    public enum State { Idle, Starting, Listening, Writing }
    public State Now { get; private set; }
    public string Problem { get; private set; } = "";
    public event Action<string> Heard;

    const int Rate = 16000, Longest = 20; // seconds
    AudioClip clip;
    string device;
    bool wasHolding;
    float startedAt;
    int got;

    void Update()
    {
        var pad = Gamepad.current;
        var keys = Keyboard.current;
        bool holding = (pad != null && pad.rightShoulder.isPressed) || (keys != null && keys.vKey.isPressed);
        bool pressed = holding && !wasHolding;
        wasHolding = holding;

        if (pressed && Now == State.Idle) Begin();
        if (Now != State.Starting && Now != State.Listening) return;

        bool full = Now == State.Listening && !Microphone.IsRecording(device); // talked for the longest time
        int at = Microphone.GetPosition(device);
        if (full) got = clip.samples;
        else if (at > 0) { got = at; Now = State.Listening; }

        if (!holding || full) End();
        else if (Now == State.Starting && Time.time - startedAt > 4f)
        {
            Microphone.End(device);
            Stop("The mic didn't start. Check System Settings, Privacy, Microphone, and turn on Unity.");
        }
    }

    void Begin()
    {
        Problem = "";
        device = PickMic();
        if (device == null) { Stop("No microphone found."); return; }
        clip = Microphone.Start(device, false, Longest, Rate);
        if (clip == null) { Stop("The mic didn't start."); return; }
        got = 0;
        startedAt = Time.time;
        Now = State.Starting;
    }

    string PickMic()
    {
        string any = null;
        foreach (string name in Microphone.devices)
        {
            if (microphone.Length > 0 && name.Contains(microphone)) return name;
            string low = name.ToLower();
            if (microphone.Length == 0 && (low.Contains("macbook") || low.Contains("built-in") || low.Contains("imac"))) return name;
            if (any == null || !low.Contains("airpods")) any = name;
        }
        return any;
    }

    void End()
    {
        Microphone.End(device);
        if (got < Rate * 0.3f) { Stop("Hold the button the whole time you talk."); return; }

        var all = new float[got * clip.channels];
        clip.GetData(all, 0);
        var sound = new float[got];
        float loudest = 0f;
        for (int i = 0; i < got; i++)
        {
            sound[i] = all[i * clip.channels];
            loudest = Mathf.Max(loudest, Mathf.Abs(sound[i]));
        }
        if (loudest < 0.002f)
        {
            Stop("I only heard silence. Check System Settings, Privacy, Microphone, and turn on Unity.");
            return;
        }
        Now = State.Writing;
        StartCoroutine(ToText(sound, clip.frequency));
    }

    void Stop(string why) { Problem = why; Now = State.Idle; if (why.Length > 0) UnityEngine.Debug.LogWarning("Listening: " + why); }

    IEnumerator ToText(float[] sound, int rate)
    {
        string yap = null;
        foreach (string place in yapPlaces) if (File.Exists(place)) { yap = place; break; }
        if (yap == null) { Stop("I need yap to understand speech. In Terminal, run: brew install yap"); yield break; }

        string path = Path.Combine(Application.temporaryCachePath, "you-" + Guid.NewGuid().ToString("N") + ".wav");
        Process run = null;
        Task<string> words = null, trouble = null;
        try
        {
            File.WriteAllBytes(path, Wav.Write(sound, rate));
            var how = new ProcessStartInfo(yap)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            how.ArgumentList.Add("transcribe");
            how.ArgumentList.Add("--locale"); how.ArgumentList.Add(language);
            how.ArgumentList.Add(path);
            run = Process.Start(how);
            words = run.StandardOutput.ReadToEndAsync();
            trouble = run.StandardError.ReadToEndAsync();
        }
        catch (Exception e) { UnityEngine.Debug.LogWarning("yap didn't start: " + e.Message); }

        float began = Time.time;
        while (run != null && !(run.HasExited && words.IsCompleted && trouble.IsCompleted) && Time.time - began < 90f)
        {
            // The first time, your Mac downloads what it needs to understand speech.
            if (Time.time - began > 6f) Problem = "Getting speech ready. This only happens the first time.";
            yield return null;
        }
        string text = "";
        try
        {
            if (run != null && !run.HasExited) run.Kill();
            if (words != null && words.IsCompleted) text = words.Result;
            if (text.Trim().Length == 0 && trouble != null && trouble.IsCompleted && trouble.Result.Trim().Length > 0)
                UnityEngine.Debug.LogWarning("yap said: " + trouble.Result.Trim());
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception e) { UnityEngine.Debug.LogWarning("Couldn't read what you said: " + e.Message); }

        text = string.Join(" ", text.Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length == 0) { Stop("I didn't catch that. Try again."); yield break; }
        Problem = "";
        Now = State.Idle;
        UnityEngine.Debug.Log("You said: " + text);
        if (Heard != null) Heard(text);
    }
}
