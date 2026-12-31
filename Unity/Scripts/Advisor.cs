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
// CHANGED: it has a natural voice (Kokoro) that runs on the Mac, so it's free. Set it up with voice/setup.sh.
// The Mac's built-in voice is the backup. Press M to mute.
// Press T to test the sound: it goes to your left and says "left", then to your right and says "right".
// The Clutter Scout adds it for you. You don't need to put it in the scene.
public partial class Advisor : MonoBehaviour
{
    // CHANGED: new. Others to try: af_bella, af_nicole, bf_emma (British)
    public string naturalVoice = "af_heart";
    public float naturalSpeed = 1.05f;
    [Header("Backup voice")]
    public string voice = "";          // empty = your Mac's own voice. Terminal: say -v '?' lists the others
    public int wordsPerMinute = 190;
    public float remindAfterSeconds = 12f;
    public float voiceDelay = 0.2f; // CHANGED: AirPods play sound a little late, so her lips wait this long. Tune with [ and ]
    public float speakerDelay = 0.03f; // CHANGED: new. The same for the Mac's own speakers, which are much faster
    bool OnSpeakers { get { return natural != null && natural.Speaker == "other"; } }
    float Delay { get { return OnSpeakers ? speakerDelay : voiceDelay; } }

    [HideInInspector] public ClutterScout scout;

    NaturalVoice natural;
    readonly Dictionary<string, int> orders = new Dictionary<string, int>(); // sentences the natural voice is making
    AudioSource speaker;
    // CHANGED: she has a human body now. The ball is only used if the body is missing, and for the sound test.
    AdvisorBody body;
    Vector3 stoodFor;      // where you were when she last picked a spot
    float turnedAwaySince, pointUntil, nextAside;
    ClutterScout.Finding placedFor;
    Transform orb;
    readonly Dictionary<string, AudioClip> ready = new Dictionary<string, AudioClip>();
    readonly HashSet<string> making = new HashSet<string>();
    readonly float[] loudness = new float[256];
    readonly Dictionary<string, MouthTrack> mouths = new Dictionary<string, MouthTrack>();
    MouthTrack mouth;      // the lip shapes for the line she's saying
    float mouthTime, tuneTextUntil;
    int makingNow, lineNumber, reminders;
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

        // CHANGED: new
        natural = new NaturalVoice(Path.Combine(NaturalVoice.Folder, "env/bin/python"), Path.Combine(NaturalVoice.Folder, "speak.py"),
                                   naturalVoice, naturalSpeed);
        if (natural.Working) StartCoroutine(VoiceReport());
        else UnityEngine.Debug.Log("Advisor: the natural voice is " + natural.Problem + ", so she uses the Mac's voice.");

        speaker = gameObject.AddComponent<AudioSource>();
        speaker.playOnAwake = false;
        speaker.spatialBlend = 1f; // the sound comes from the orb's spot
        speaker.spread = 50f;      // never only in one ear
        speaker.minDistance = 2f;
        speaker.maxDistance = 20f;
        speaker.rolloffMode = AudioRolloffMode.Linear;

        // CHANGED: build the human body
        body = new GameObject("Advisor human").AddComponent<AdvisorBody>();
        if (body.Build(scout, "Advisor", new Color(0.8f, 0.6f, 1f), "body", "head", "hair"))
        {
            orb.gameObject.SetActive(false);
            scout.AdvisorHead = body.HeadSpot;
            Transform eyes = Camera.main.transform;
            if (body.FindPlace(eyes.position, eyes.forward, null, out Vector3 spot)) body.Teleport(spot);
            stoodFor = eyes.position;
        }
        voiceDelay = PlayerPrefs.GetFloat("Advisor voice delay", voiceDelay);
        speakerDelay = PlayerPrefs.GetFloat("Advisor speaker delay", speakerDelay);
        transform.position = HomeSpot();
        scout.OnAnswer += Answered;
        StartListening(); // CHANGED: you can talk to her now
        Say("Hey! I'm your advisor. Press X and I'll send the team in. If you want to talk to me, just hold the right bumper."); // CHANGED: all her lines sound more like a person
    }

    void OnDestroy()
    {
        if (scout != null) scout.OnAnswer -= Answered;
        if (natural != null) natural.Stop(); // CHANGED: new
    }

    // CHANGED: new. Shows in the Console how fast the voice is.
    IEnumerator VoiceReport()
    {
        float began = Time.realtimeSinceStartup;
        while (natural.Working && !natural.Loaded) yield return null;
        if (!natural.Working) yield break;
        UnityEngine.Debug.Log("Advisor: her voice took " + (Time.realtimeSinceStartup - began).ToString("0.0") + " seconds to load.");
        foreach (string s in Yeses) Prepare(s); // these come right after a nod, so have them ready
        foreach (string s in Nos) Prepare(s);
        while (natural.Slowness == 0) yield return null;
        yield return new WaitForSeconds(20f);
        UnityEngine.Debug.Log("Advisor: it takes her " + natural.Slowness.ToString("0.00") + " seconds to make 1 second of speech.");
    }

    static readonly string[] Yeses = { "Got it.", "Okay, on the list.", "Yep, adding that.", "Sure thing." };
    static readonly string[] Nos = { "No problem, we'll leave it.", "Okay, skipping that one.", "Fair enough.", "Alright, it stays." };

    void Update()
    {
        var keys = Keyboard.current;
        if (keys != null && keys.mKey.wasPressedThisFrame)
        {
            muted = !muted;
            if (muted) speaker.Stop();
        }

        // CHANGED: lip sync tuning. L says words that shut her lips, [ makes her lips earlier, ] later.
        if (keys != null && keys.lKey.wasPressedThisFrame && !muted)
        {
            Say("Bob. Pop. Bob. Pop. Bob. Pop.");
            letItFinish = true;
        }
        if (keys != null && (keys.leftBracketKey.wasPressedThisFrame || keys.rightBracketKey.wasPressedThisFrame))
        {
            // CHANGED: AirPods and speakers each remember their own setting
            float next = Mathf.Clamp(Delay + (keys.rightBracketKey.wasPressedThisFrame ? 0.03f : -0.03f), -0.1f, 0.6f);
            if (OnSpeakers) speakerDelay = next; else voiceDelay = next;
            PlayerPrefs.SetFloat(OnSpeakers ? "Advisor speaker delay" : "Advisor voice delay", next);
            tuneTextUntil = Time.time + 3f;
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
        UpdateChat(); // CHANGED
        if (scout.CurrentPhase == ClutterScout.Phase.Ready && !Chatting) Guide();
        scout.SpokenFor = spokenFor; // CHANGED: the screen only asks about the thing she's asking about
    }

    // CHANGED: new. Checks that sound really comes from the side the ball is on.
    IEnumerator TestSides()
    {
        testing = true;
        orb.gameObject.SetActive(true);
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
        if (body.Ready) orb.gameObject.SetActive(false);
        spokenFor = null; // asks the current question again
    }

    // ---------------- what it says ----------------

    void PhaseChanged()
    {
        target = spokenFor = null;
        finished = false;
        // CHANGED: a small job you asked for gets a small update, not the whole speech
        if (scout.Mission.Length > 0)
        {
            if (lastPhase == ClutterScout.Phase.Checking && scout.ScoutFound > 0 && scout.MissionResult.Length == 0 && scout.SentScout)
                Tell("Ooh, the Scout found something. Let's see what the Skeptic thinks.");
            else if (lastPhase == ClutterScout.Phase.Ready)
            {
                foreach (var f in scout.Unanswered()) PrepareAll(Question(f));
                Tell(scout.MissionResult);
            }
            return;
        }
        if (lastPhase == ClutterScout.Phase.Scouting && (thinking || replying)) return; // she just told you
        if (lastPhase == ClutterScout.Phase.Scouting) Say(Pick("Okay, the Scout's having a look around.", "Alright, the Scout's on it."));
        else if (lastPhase == ClutterScout.Phase.Checking)
            Say(scout.ScoutFound == 0 ? "Hm, the Scout didn't spot anything."
                : "The Scout spotted " + Spoken(scout.ScoutFound, "thing") + ". Let's see if the Skeptic agrees.");
        else if (lastPhase == ClutterScout.Phase.Ready)
        {
            var left = scout.Unanswered();
            foreach (var f in left) PrepareAll(Question(f)); // get the questions ready so they start right away
            string line = "Okay, they're done. ";
            if (scout.ScoutFound == 0) line = "Honestly, this room looks pretty tidy.";
            else if (scout.ThrownOut > 0)
                line += "The Skeptic crossed off " + SpokenNumber(scout.ThrownOut) + ". " + scout.FirstMistake;
            else line += "The Skeptic agrees with all of it.";
            if (left.Count > 0)
            {
                line += scout.ThrownOut > 0 ? " Let's go through the rest." : " Let's go through it.";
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
            && (asked == target || Time.time - askedSince > 0.6f))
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
            else { target = Nearest(left); reminders = 0; Say(Pick("First one's ", "Let's see. This one's ") + Place(target) + "."); }
        }
        else if (asked == null && Time.time - lastTalk > remindAfterSeconds && reminders < 2)
        {
            reminders++;
            spokenFor = null;
            Say(Pick("It's ", "Over here. It's ") + Place(target) + ".");
        }
    }

    void Answered(ClutterScout.Finding f, bool yes)
    {
        if (scout.CurrentPhase != ClutterScout.Phase.Ready) return;
        string line = Pick(yes ? Yeses : Nos);
        if (body.Ready) body.Gesture(yes ? "Yes" : "No"); // CHANGED: she nods or shakes back

        quietUntil = Time.time + 1.2f;
        spokenFor = null;
        target = null;
        var left = scout.Unanswered();
        if (left.Count == 0) { Finish(line + " "); return; }
        target = Nearest(left);
        reminders = 0;
        Say(line + " " + Pick("Next one's ", "Now, there's one ", "Okay, this one's ") + Place(target) + ".");
    }

    void Finish(string before = "")
    {
        finished = true;
        target = null;
        int n = scout.ApprovedCount;
        Say(before + (n == 0 ? "And that's it. Nothing to clean up, nice."
                    : "And that's everything! You've got " + Spoken(n, "thing") + " to tidy up."));
    }

    static string Question(ClutterScout.Finding f)
    {
        // CHANGED: the Skeptic writes this question itself, because it saw the item. So every question is different.
        if (f.ask.Length > 0) return Capital(f.ask);
        return "What about the " + f.name.ToLower() + "? Should we tidy that up?";
    }

    // CHANGED: new. Says one of these, never the same one twice in a row.
    string Pick(params string[] ways) { return ways[picks++ % ways.Length]; }
    int picks;

    // CHANGED: new. People say "three things", not "3 thing(s)".
    static string SpokenNumber(int n)
    {
        string[] words = { "none", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve" };
        return n >= 0 && n < words.Length ? words[n] : n.ToString();
    }
    static string Spoken(int n, string thing) { return SpokenNumber(n) + " " + thing + (n == 1 ? "" : "s"); }

    // "look a bit to your left, on the floor: black cable." This one is only for Claude to read.
    string Where(ClutterScout.Finding f) { return "look " + Place(f) + ": " + f.name + "."; }

    // "a bit to your left, down on the floor"
    string Place(ClutterScout.Finding f)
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
        if (f.spot.y < 0.25f) way += ", down on the floor";
        return way;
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

    // ---------------- the voice ----------------

    void Say(string line)
    {
        line = Capital(line);
        lineNumber++;
        letItFinish = false;
        speaker.Stop();
        mouth = null;
        subtitle = line;
        subtitleUntil = Time.time + 1f + line.Length / 16f; // long enough to read, even when muted
        if (muted) return;
        waitingForSound = true;
        StartCoroutine(Speak(line, lineNumber));
    }

    // CHANGED: says it sentence by sentence, so she starts talking while the rest is still being made.
    IEnumerator Speak(string line, int number)
    {
        List<string> parts = NaturalVoice.Sentences(line, s => ready.ContainsKey(s));
        var urgent = new List<int>();
        foreach (string part in parts)
        {
            Prepare(part);
            if (!ready.ContainsKey(part) && orders.TryGetValue(part, out int id)) urgent.Add(id);
        }
        if (urgent.Count > 0 && natural.Working) natural.Hurry(urgent);

        foreach (string part in parts)
        {
            waitingForSound = true;
            float giveUp = Time.time + 15f;
            while (!ready.ContainsKey(part) && Time.time < giveUp && number == lineNumber && !muted) yield return null;
            if (number != lineNumber) yield break; // something newer to say
            if (muted) break;
            if (!ready.TryGetValue(part, out AudioClip clip) || clip == null) continue;
            speaker.clip = clip;
            speaker.Play();
            waitingForSound = false;
            mouths.TryGetValue(part, out mouth);
            mouthTime = 0f;
            subtitleUntil = Time.time + clip.length + 0.3f;
            while (speaker.isPlaying && number == lineNumber) yield return null;
            if (number != lineNumber) yield break;
        }
        waitingForSound = false;
    }

    // CHANGED: gets a line ready before she needs it, one sentence at a time.
    void PrepareAll(string line) { foreach (string part in NaturalVoice.Sentences(line, s => ready.ContainsKey(s))) Prepare(part); }

    void Prepare(string line)
    {
        if (muted || ready.ContainsKey(line) || !making.Add(line)) return;
        string path = Path.Combine(Application.temporaryCachePath, "advisor-" + Guid.NewGuid().ToString("N") + ".wav");
        if (natural.Working) orders[line] = natural.Make(line, path);
        StartCoroutine(MakeSound(line, path));
    }

    // Turns a sentence into a sound file, then loads it.
    IEnumerator MakeSound(string line, string path)
    {
        // CHANGED: new. The natural voice comes first.
        bool made = false;
        if (orders.TryGetValue(line, out int order))
        {
            float tooLong = Time.time + 60f; // questions made ahead of time can wait in line for a while
            while (natural.Working && !natural.Finished(order, out made) && Time.time < tooLong) yield return null;
            natural.Finished(order, out made);
            if (!made) UnityEngine.Debug.LogWarning("The natural voice had a problem (" + natural.Problem + "), so this line uses the Mac's voice.");
        }
        if (!made) yield return MacVoice(line, path);

        AudioClip clip = null;
        System.Threading.Tasks.Task<MouthTrack> lips = null;
        try
        {
            if (File.Exists(path))
            {
                float[] sound = Wav.Read(File.ReadAllBytes(path), out int rate);
                if (sound != null && sound.Length > 0)
                {
                    clip = AudioClip.Create("Advisor", sound.Length, 1, rate, false);
                    clip.SetData(sound, 0);
                    // CHANGED: the natural voice sends exact lip shapes. The backup voice has to guess them from the sound.
                    if (File.Exists(path + ".lips")) mouths[line] = MouthTrack.Load(File.ReadAllBytes(path + ".lips"));
                    else lips = System.Threading.Tasks.Task.Run(() => MouthTrack.Make(sound, rate));
                }
                File.Delete(path);
                File.Delete(path + ".lips");
            }
            if (clip == null) UnityEngine.Debug.LogWarning("The voice made no sound for: " + line);
        }
        catch (Exception e) { UnityEngine.Debug.LogWarning("Couldn't load the voice: " + e.Message); }
        while (lips != null && !lips.IsCompleted) yield return null;
        if (lips != null && lips.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) mouths[line] = lips.Result;
        ready[line] = clip;
    }

    // The backup: the voice that comes with the Mac.
    IEnumerator MacVoice(string line, string path)
    {
        while (makingNow >= 3) yield return null;
        makingNow++;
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
        try { if (say != null && !say.HasExited) say.Kill(); } catch { }
        makingNow--;
    }

    // ---------------- moving ----------------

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

    // CHANGED: new. Decides where she stands and what she does.
    void MoveBody()
    {
        Transform eyes = Camera.main.transform;
        bool pickSpot = false;
        // CHANGED: steps aside while the others work, so she doesn't block your view of them
        bool working = scout.CurrentPhase == ClutterScout.Phase.Scouting || scout.CurrentPhase == ClutterScout.Phase.Checking;
        if (working)
        {
            if (Time.time > nextAside && !body.Walking)
            {
                nextAside = Time.time + 2f;
                var things = new List<Vector3> { eyes.position + eyes.forward * 3f };
                Vector3 here = body.transform.position; here.y = 0f;
                Vector3 you = eyes.position; you.y = 0f;
                if (AdvisorBody.InTheWay(here, you, things) > 0.3f || Vector3.Distance(here, you) < 0.8f)
                {
                    Vector3 place = body.QuietPlace(you, things);
                    if (Vector3.Distance(place, here) > 0.4f) body.WalkTo(place);
                }
            }
            stoodFor = eyes.position;
            turnedAwaySince = Time.time;
        }
        else if (Time.time < quietUntil) { } // CHANGED: finishes her nod before walking off
        else if (target != placedFor)
        {
            placedFor = target;
            pickSpot = true;
            pointUntil = Time.time + 60f;
        }
        else if (!body.Walking)
        {
            Vector3 toHer = body.transform.position - eyes.position; toHer.y = 0f;
            Vector3 moved = eyes.position - stoodFor; moved.y = 0f;
            Vector3 ahead = eyes.forward; ahead.y = 0f;
            if (Vector3.Angle(ahead, toHer) < 60f) turnedAwaySince = Time.time;
            // Follows you if you walk off, get too close, or keep looking the other way.
            pickSpot = moved.magnitude > 0.8f || toHer.magnitude < 0.55f
                    || (target == null && Time.time - turnedAwaySince > 3f);
        }
        if (pickSpot)
        {
            stoodFor = eyes.position;
            turnedAwaySince = Time.time;
            Vector3? thing = null;
            if (target != null) thing = target.spot;
            if (body.FindPlace(eyes.position, eyes.forward, thing, out Vector3 spot) && body.WorthWalking(spot, eyes.position)) body.WalkTo(spot);
        }
        body.talking = speaker.isPlaying;
        MoveLips();
        // Points while she's telling you about it, then lowers her arm.
        if (target != null && Talking) pointUntil = Time.time + 1.5f;
        body.pointAt = target != null && Time.time < pointUntil ? target.spot : (Vector3?)null;
        transform.position = body.Mouth; // the voice comes from her mouth
    }

    // CHANGED: new. Shows the lip shape that fits the sound you're hearing right now.
    void MoveLips()
    {
        if (speaker.isPlaying) mouthTime = speaker.timeSamples / (float)speaker.clip.frequency;
        else mouthTime += Time.deltaTime; // the last bit of sound is still on its way to your ears
        float now = mouthTime - Delay + 0.03f; // real lips move a touch before the sound
        if (PhoneBridge.Watching) now += PhoneBridge.PhoneBehind; // CHANGED: the phone shows her a bit late, so her lips start early
        body.mouthOpen = mouth == null ? 0f : MouthTrack.At(mouth.open, now);
        body.mouthWide = mouth == null ? 0f : MouthTrack.At(mouth.wide, now);
        body.mouthRound = mouth == null ? 0f : MouthTrack.At(mouth.round, now);
    }

    float Loudness()
    {
        if (!speaker.isPlaying) return 0f;
        speaker.GetOutputData(loudness, 0);
        float sum = 0f;
        foreach (float s in loudness) sum += s * s;
        return Mathf.Sqrt(sum / loudness.Length);
    }

    void Move()
    {
        if (body.Ready && !testing) { MoveBody(); return; }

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
        float loud = Loudness();
        float size = 0.14f + Mathf.Min(loud * 0.4f, 0.06f);
        orb.localScale = Vector3.Lerp(orb.localScale, Vector3.one * size, 12f * Time.deltaTime);
    }

    // CHANGED: new. What she's saying, for the phone.
    public void Fill(RoomScene s)
    {
        s.chat = ChatLine();
        s.listening = ears != null && ears.Now == Listener.State.Listening;
        if (Talking) s.subtitle = subtitle;
    }

    void OnGUI()
    {
        ChatText(); // CHANGED
        if (Time.time < tuneTextUntil)
            GUI.Label(new Rect(10, Screen.height * 0.5f, 600, 40), "Lip delay (" + (OnSpeakers ? "speakers" : "AirPods") + "): " + Delay.ToString("0.00") + " seconds",
                new GUIStyle(GUI.skin.label) { fontSize = 26 });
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
