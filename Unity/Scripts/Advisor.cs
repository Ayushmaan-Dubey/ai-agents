using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;

// The Advisor stays with you and is the only agent that talks to you.
// It tells you what the team is doing, flies to each find, and asks you about it out loud.
// Its voice comes from where it is, so you hear it on your left or right.
// It uses the Mac's built-in voice, so it's free. Press M to mute.
// Press T to test the sound: it goes to your left and says "left", then to your right and says "right".
// The Clutter Scout adds it for you. You don't need to put it in the scene.
public class Advisor : MonoBehaviour
{
    public string voice = "";          // empty = your Mac's own voice. Terminal: say -v '?' lists the others
    public int wordsPerMinute = 190;
    public float remindAfterSeconds = 12f;

    [HideInInspector] public ClutterScout scout;

    AudioSource speaker;
    Transform orb;
    readonly Dictionary<string, AudioClip> ready = new Dictionary<string, AudioClip>();
    readonly HashSet<string> making = new HashSet<string>();
    readonly float[] loudness = new float[256];
    int makingNow, lineNumber, reminders, praise;
    string subtitle = "";
    float subtitleUntil, lastTalk, askedSince;
    bool muted, waitingForSound, finished, letItFinish;
    float quietUntil;
    bool testing;
    Vector3 testSpot;
    ClutterScout.Phase lastPhase = ClutterScout.Phase.Idle;
    ClutterScout.Finding target, spokenFor, lastAsked;

    bool Talking { get { return waitingForSound || speaker.isPlaying || Time.time < subtitleUntil; } }

    void Start()
    {
        orb = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
        orb.name = "Advisor body";
        Destroy(orb.GetComponent<Collider>()); // it must not block you
        orb.SetParent(transform, false);
        orb.localScale = Vector3.one * 0.14f;
        var look = orb.GetComponent<Renderer>();
        look.material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        look.material.SetColor("_BaseColor", new Color(0.75f, 0.55f, 1f));
        scout.HideInPictures(look);

        speaker = gameObject.AddComponent<AudioSource>();
        speaker.playOnAwake = false;
        speaker.spatialBlend = 1f; // the sound comes from the orb's spot
        speaker.spread = 50f;      // never only in one ear
        speaker.minDistance = 2f;
        speaker.maxDistance = 20f;
        speaker.rolloffMode = AudioRolloffMode.Linear;

        transform.position = HomeSpot();
        scout.OnAnswer += Answered;
        Say("Hi, I'm your advisor. Press X, and I'll send the team to look around.");
    }

    void OnDestroy()
    {
        if (scout != null) scout.OnAnswer -= Answered;
    }

    void Update()
    {
        var keys = Keyboard.current;
        if (keys != null && keys.mKey.wasPressedThisFrame)
        {
            muted = !muted;
            if (muted) speaker.Stop();
        }

        // CHANGED: new sound test
        if (keys != null && keys.tKey.wasPressedThisFrame && !testing && !muted) StartCoroutine(TestSides());
        if (testing) { Move(); return; }

        Move();
        if (Talking) lastTalk = Time.time;

        if (scout.CurrentPhase != lastPhase)
        {
            lastPhase = scout.CurrentPhase;
            PhaseChanged();
        }
        if (scout.CurrentPhase == ClutterScout.Phase.Ready) Guide();
    }

    // CHANGED: new. Checks that sound really comes from the side the ball is on.
    IEnumerator TestSides()
    {
        testing = true;
        for (int side = -1; side <= 1; side += 2)
        {
            Transform eyes = Camera.main.transform;
            Vector3 ahead = eyes.forward; ahead.y = 0f; ahead.Normalize();
            testSpot = eyes.position + Vector3.Cross(Vector3.up, ahead) * side * 1.5f;
            transform.position = testSpot;
            Say(side < 0 ? "This is your left side." : "This is your right side.");
            yield return new WaitForSeconds(0.2f);
            float giveUp = Time.time + 12f;
            while (Talking && Time.time < giveUp) yield return null;
        }
        testing = false;
        spokenFor = null; // asks the current question again
    }

    // ---------------- what it says ----------------

    void PhaseChanged()
    {
        target = spokenFor = null;
        finished = false;
        if (lastPhase == ClutterScout.Phase.Scouting) Say("Okay. The Scout is taking pictures of the room.");
        else if (lastPhase == ClutterScout.Phase.Checking)
            Say("The Scout found " + Count(scout.ScoutFound, "thing") + ". Now the Skeptic is double-checking.");
        else if (lastPhase == ClutterScout.Phase.Ready)
        {
            var left = scout.Unanswered();
            foreach (var f in left) Prepare(Question(f)); // get the questions ready so they start right away
            string line = "All done. ";
            if (scout.ScoutFound == 0) line += "The room looks tidy.";
            else if (scout.ThrownOut > 0)
                line += "The Skeptic threw out " + Count(scout.ThrownOut, "mistake") + ". " + scout.FirstMistake; // CHANGED: much shorter
            else line += "The Skeptic agreed with everything.";
            if (left.Count > 0)
            {
                target = Nearest(left);
                reminders = 0;
                line += " Let's go through them. " + Capital(Where(target));
            }
            else finished = true;
            Say(line);
            letItFinish = true; // don't cut off the results
        }
    }

    void Guide()
    {
        var asked = scout.Asked;
        if (asked != lastAsked) { lastAsked = asked; askedSince = Time.time; }

        if (letItFinish && Talking) return;
        if (Time.time < quietUntil) return; // lets "Got it" come out before the next question

        // You're looking at something: ask about it. If it isn't the one I pointed to, wait a bit first.
        if (asked != null && !asked.approved && asked != spokenFor
            && (asked == target || Time.time - askedSince > 1f))
        {
            target = spokenFor = asked;
            Say(Question(asked));
            return;
        }
        if (Talking || finished) return;

        if (target == null)
        {
            var left = scout.Unanswered();
            if (left.Count == 0) Finish();
            else { target = Nearest(left); reminders = 0; Say(Where(target)); }
        }
        else if (asked == null && Time.time - lastTalk > remindAfterSeconds && reminders < 2)
        {
            reminders++;
            spokenFor = null;
            Say(Where(target));
        }
    }

    void Answered(ClutterScout.Finding f, bool yes)
    {
        if (scout.CurrentPhase != ClutterScout.Phase.Ready) return;
        string[] yeses = { "Got it, added.", "Okay, it's on the list.", "Added." };
        string[] nos = { "Okay, skipping it.", "No problem, it's gone.", "Skipped." };
        string line = (yes ? yeses : nos)[praise++ % 3];

        quietUntil = Time.time + 1.2f;
        spokenFor = null;
        target = null;
        var left = scout.Unanswered();
        if (left.Count == 0) { Finish(line + " "); return; }
        target = Nearest(left);
        reminders = 0;
        Say(line + " Next, " + Where(target));
    }

    void Finish(string before = "")
    {
        finished = true;
        target = null;
        Say(before + "That's everything. You have " + Count(scout.ApprovedCount, "thing") + " on your clean-up list.");
    }

    static string Question(ClutterScout.Finding f)
    {
        return Capital(f.name) + ". " + FirstSentence(f.why) + " Should it go on the clean-up list?";
    }

    // "a bit to your left, on the floor: black cable."
    string Where(ClutterScout.Finding f)
    {
        Transform eyes = Camera.main.transform;
        Vector3 to = f.spot - eyes.position; to.y = 0f;
        Vector3 ahead = eyes.forward; ahead.y = 0f;
        float turn = Vector3.SignedAngle(ahead, to, Vector3.up);
        float size = Mathf.Abs(turn);
        string side = turn < 0f ? "left" : "right";
        string way = size < 15f ? "right in front of you"
                   : size < 50f ? "a bit to your " + side
                   : size < 130f ? "on your " + side
                   : "behind you";
        if (f.spot.y < 0.25f) way += ", on the floor";
        return "look " + way + ": " + f.name + ".";
    }

    ClutterScout.Finding Nearest(List<ClutterScout.Finding> list)
    {
        // The smallest head turn comes first, so you aren't spinning around.
        Transform eyes = Camera.main.transform;
        ClutterScout.Finding best = null;
        float bestAngle = float.MaxValue;
        foreach (var f in list)
        {
            float angle = Vector3.Angle(eyes.forward, f.spot - eyes.position);
            if (angle < bestAngle) { bestAngle = angle; best = f; }
        }
        return best;
    }

    static string Count(int n, string thing) { return n + " " + thing + (n == 1 ? "" : "s"); }

    static string Capital(string s) { return string.IsNullOrEmpty(s) ? "This" : char.ToUpper(s[0]) + s.Substring(1); }

    static string FirstSentence(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = Capital(s.Trim());
        int end = s.IndexOf(". ", StringComparison.Ordinal);
        if (end > 0) s = s.Substring(0, end);
        return s.TrimEnd('.') + ".";
    }

    // ---------------- the voice ----------------

    void Say(string line)
    {
        line = Capital(line);
        lineNumber++;
        letItFinish = false;
        speaker.Stop();
        subtitle = line;
        subtitleUntil = Time.time + 1f + line.Length / 16f; // long enough to read, even when muted
        if (muted) return;
        waitingForSound = true;
        StartCoroutine(Speak(line, lineNumber));
    }

    IEnumerator Speak(string line, int number)
    {
        Prepare(line);
        float giveUp = Time.time + 10f;
        while (!ready.ContainsKey(line) && Time.time < giveUp && number == lineNumber) yield return null;
        if (number != lineNumber) yield break; // something newer to say
        waitingForSound = false;
        if (muted || !ready.TryGetValue(line, out AudioClip clip) || clip == null) yield break;
        speaker.clip = clip;
        speaker.Play();
        subtitleUntil = Time.time + clip.length + 0.3f;
    }

    void Prepare(string line)
    {
        if (muted || ready.ContainsKey(line) || !making.Add(line)) return;
        StartCoroutine(MakeSound(line));
    }

    // Asks the Mac to read the line into a sound file, then loads it.
    IEnumerator MakeSound(string line)
    {
        while (makingNow >= 3 && line != subtitle) yield return null; // the line being said now goes first
        makingNow++;
        string path = Path.Combine(Application.temporaryCachePath, "advisor-" + Guid.NewGuid().ToString("N") + ".wav");
        Process say = null;
        try
        {
            var how = new ProcessStartInfo("/usr/bin/say")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true };
            how.ArgumentList.Add("-o"); how.ArgumentList.Add(path);
            how.ArgumentList.Add("--data-format=LEI16@22050");
            how.ArgumentList.Add("-r"); how.ArgumentList.Add(wordsPerMinute.ToString());
            if (voice.Length > 0) { how.ArgumentList.Add("-v"); how.ArgumentList.Add(voice); }
            how.ArgumentList.Add("-f"); how.ArgumentList.Add("-"); // the words go in separately, never as a command
            say = Process.Start(how);
            say.StandardInput.Write(line.Replace("[[", " ").Replace("]]", " "));
            say.StandardInput.Close();
        }
        catch (Exception e) { UnityEngine.Debug.LogWarning("The Mac voice didn't start: " + e.Message); }

        float giveUp = Time.time + 10f;
        while (say != null && !say.HasExited && Time.time < giveUp) yield return null;

        AudioClip clip = null;
        try
        {
            if (say != null && !say.HasExited) say.Kill();
            if (File.Exists(path))
            {
                float[] sound = Wav.Read(File.ReadAllBytes(path), out int rate);
                if (sound != null && sound.Length > 0)
                {
                    clip = AudioClip.Create("Advisor", sound.Length, 1, rate, false);
                    clip.SetData(sound, 0);
                }
                File.Delete(path);
            }
            if (clip == null) UnityEngine.Debug.LogWarning("The Mac voice made no sound for: " + line);
        }
        catch (Exception e) { UnityEngine.Debug.LogWarning("Couldn't load the Mac voice: " + e.Message); }
        ready[line] = clip;
        makingNow--;
    }

    // ---------------- the body: a floating ball for now ----------------

    Vector3 HomeSpot()
    {
        // In front of you and to the right, a little below eye level.
        Transform eyes = Camera.main.transform;
        Vector3 ahead = eyes.forward; ahead.y = 0f;
        if (ahead.sqrMagnitude < 0.001f) ahead = Vector3.forward;
        ahead.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, ahead);
        return eyes.position + ahead * 1.1f + right * 0.55f + Vector3.down * 0.2f;
    }

    void Move()
    {
        Vector3 goal = HomeSpot();
        if (target != null && target.marker != null)
        {
            // Beside the thing it's talking about, not on top of its marker.
            Vector3 toYou = Camera.main.transform.position - target.spot; toYou.y = 0f;
            Vector3 side = Vector3.Cross(Vector3.up, toYou.normalized);
            goal = target.spot + toYou.normalized * 0.2f + side * 0.28f + Vector3.up * 0.3f;
        }
        if (testing) goal = testSpot;
        goal.y += Mathf.Sin(Time.time * 2f) * 0.02f;
        transform.position = Vector3.Lerp(transform.position, goal, 1f - Mathf.Exp(-3f * Time.deltaTime));

        // Pulses with its voice.
        float loud = 0f;
        if (speaker.isPlaying)
        {
            speaker.GetOutputData(loudness, 0);
            foreach (float s in loudness) loud += s * s;
            loud = Mathf.Sqrt(loud / loudness.Length);
        }
        float size = 0.14f + Mathf.Min(loud * 0.4f, 0.06f);
        orb.localScale = Vector3.Lerp(orb.localScale, Vector3.one * size, 12f * Time.deltaTime);
    }

    void OnGUI()
    {
        if (!Talking || subtitle.Length == 0) return;
        var words = new GUIStyle(GUI.skin.label) { fontSize = 20, wordWrap = true, alignment = TextAnchor.MiddleCenter };
        float w = Screen.width * 0.56f;
        float h = words.CalcHeight(new GUIContent(subtitle), w - 20) + 10;
        var box = new Rect(Screen.width * 0.42f, Screen.height - h - 8, w, h) // CHANGED: no longer covers the text on the left
           ;
        GUI.color = new Color(0f, 0f, 0f, 0.75f);
        GUI.DrawTexture(box, Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUI.Label(new Rect(box.x + 10, box.y, w - 20, h), subtitle, words);
    }
}
