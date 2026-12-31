using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

// Lets the iPhone join this room. It adds itself when you press Play.
// - The phone says where your head is, and this moves the Main Camera there. So the agents see YOU move,
//   nodding works, their voices come from the right side, and the Mac's screen shows what you see.
// - The controller is paired to the phone, so this pretends to be that controller here.
// - It tells the phone how each agent is standing, about 30 times a second. The phone draws them itself.
[DefaultExecutionOrder(200)] // runs after the agents have moved
public class PhoneBridge : MonoBehaviour
{
    public static bool Watching { get; private set; }   // true while the phone is connected
    public const float PhoneBehind = 0.13f;             // the phone shows the agents this many seconds late

    RoomServer server;
    PlayerMove you;
    ClutterScout scout;
    Advisor advisor;
    Crew crew;
    Gamepad pad;
    readonly Queue<HeadReport> reports = new Queue<HeadReport>();
    volatile bool joined;
    string sentScene = "", sentSetup = "";
    float nextFrame, nextScene;
    float yaw;
    bool hasYaw;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AddMyself()
    {
        Watching = false;
        if (FindFirstObjectByType<PlayerMove>() == null || FindFirstObjectByType<ClutterScout>() == null) return;
        new GameObject("Phone bridge").AddComponent<PhoneBridge>();
    }

    void Start()
    {
        // The headset project's build.sh makes this code. The phone app has the same one inside.
        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config/clutter-scout/phone_code");
        string code = File.Exists(file) ? File.ReadAllText(file).Trim() : "";
        if (code.Length < 16) { Debug.Log("Phone bridge: no phone app has been built yet, so it's off."); return; }
        you = FindFirstObjectByType<PlayerMove>();
        scout = FindFirstObjectByType<ClutterScout>();
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus; // buttons work even when another window is in front
        server = new RoomServer(RoomWire.Port, code)
        {
            Joined = () => joined = true,
            Heard = (kind, body) =>
            {
                if (kind != RoomWire.Report) return;
                HeadReport r = RoomWire.ReadReport(body);
                lock (reports) { reports.Enqueue(r); while (reports.Count > 120) reports.Dequeue(); }
            }
        };
        try { server.Start(); Debug.Log("Phone bridge: ready. Open Headset Room on your phone."); }
        catch (Exception e) { Debug.LogError("Phone bridge: couldn't start. " + e.Message); server = null; }
    }

    void OnDisable()
    {
        Watching = false;
        server?.Stop();
        server = null;
        if (pad != null) InputSystem.RemoveDevice(pad);
        pad = null;
    }

    void Update()
    {
        if (server == null) return;
        bool now = server.pipe.Connected;
        if (now != Watching)
        {
            Watching = now;
            hasYaw = false;
            Debug.Log(now ? "Phone bridge: your phone is in the room." : "Phone bridge: your phone left.");
            if (now && pad == null) pad = InputSystem.AddDevice<Gamepad>("Phone controller");
            if (!now && pad != null) { InputSystem.RemoveDevice(pad); pad = null; }
        }
        if (joined) { joined = false; sentScene = sentSetup = ""; }

        while (true)
        {
            HeadReport r;
            lock (reports) { if (reports.Count == 0) break; r = reports.Dequeue(); }
            if (pad == null) continue;
            Use(r);
        }
    }

    void Use(HeadReport r)
    {
        foreach (float v in r.head) if (float.IsNaN(v) || float.IsInfinity(v)) return;
        var place = new Vector3(Mathf.Clamp(r.head[0], -20f, 20f), Mathf.Clamp(r.head[1], 0f, 5f), Mathf.Clamp(r.head[2], -20f, 20f));
        var turn = new Quaternion(r.head[3], r.head[4], r.head[5], r.head[6]).normalized;

        // The angles nodding and shaking are read from. Yaw keeps counting past 180, so it never jumps.
        Vector3 ahead = turn * Vector3.forward;
        float pitch = -Mathf.Asin(Mathf.Clamp(ahead.y, -1f, 1f)) * Mathf.Rad2Deg;
        float facing = Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg;
        yaw = hasYaw ? yaw + Mathf.DeltaAngle(yaw, facing) : facing;
        hasYaw = true;
        you.Drive(place, turn, yaw, pitch);

        var state = new GamepadState();
        if ((r.buttons & HeadReport.X) != 0) state = state.WithButton(GamepadButton.X);
        if ((r.buttons & HeadReport.A) != 0) state = state.WithButton(GamepadButton.A);
        if ((r.buttons & HeadReport.B) != 0) state = state.WithButton(GamepadButton.B);
        if ((r.buttons & HeadReport.RB) != 0) state = state.WithButton(GamepadButton.RightShoulder);
        InputSystem.QueueStateEvent(pad, state);
        pad.MakeCurrent();
    }

    // ---------------- telling the phone what's going on ----------------

    void LateUpdate()
    {
        if (server == null || !Watching) return;
        if (crew == null) crew = FindFirstObjectByType<Crew>();
        if (advisor == null) advisor = FindFirstObjectByType<Advisor>();

        if (Time.unscaledTime >= nextFrame)
        {
            nextFrame = Mathf.Max(nextFrame + 1f / 30f, Time.unscaledTime);
            SendSetup();
            server.pipe.SendNewest(RoomWire.Frame, RoomWire.Write(MakeFrame()));
        }
        if (Time.unscaledTime >= nextScene)
        {
            nextScene = Time.unscaledTime + 0.07f;
            byte[] scene = RoomWire.Write(MakeScene());
            string same = Convert.ToBase64String(scene);
            if (same != sentScene) { sentScene = same; server.pipe.Send(RoomWire.Scene, scene); }
        }
    }

    // The bone names, so the phone can match them to its own copy of each character. Sent when someone new shows up.
    void SendSetup()
    {
        var all = new List<BodySetup>();
        string names = "";
        foreach (AdvisorBody b in AdvisorBody.Everyone)
        {
            if (!b.Ready) continue;
            var s = new BodySetup { who = b.Who, shapes = b.Skin.sharedMesh.blendShapeCount, bones = new string[b.Bones.Length] };
            for (int i = 0; i < s.bones.Length; i++) s.bones[i] = b.Bones[i].name;
            all.Add(s);
            names += b.Who + " ";
        }
        if (names == sentSetup) return;
        sentSetup = names;
        server.pipe.Send(RoomWire.Setup, RoomWire.Write(all));
    }

    RoomFrame MakeFrame()
    {
        var f = new RoomFrame { time = Time.unscaledTimeAsDouble };
        foreach (AdvisorBody b in AdvisorBody.Everyone)
        {
            if (!b.Ready) continue;
            var one = new BodyFrame { who = b.Who, bones = new float[b.Bones.Length * 7], shapes = new byte[b.Skin.sharedMesh.blendShapeCount] };
            Put(one.root, 0, b.Model.position, b.Model.rotation);
            Vector3 size = b.Model.lossyScale;
            one.scale = new[] { size.x, size.y, size.z };
            for (int i = 0; i < b.Bones.Length; i++) Put(one.bones, i * 7, b.Bones[i].localPosition, b.Bones[i].localRotation);
            for (int i = 0; i < one.shapes.Length; i++) one.shapes[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(b.Skin.GetBlendShapeWeight(i)), 0, 100);
            f.bodies.Add(one);
        }
        if (crew != null) crew.Fill(f);
        return f;
    }

    RoomScene MakeScene()
    {
        var s = new RoomScene();
        scout.Fill(s);
        if (advisor != null) advisor.Fill(s);
        foreach (AdvisorBody b in AdvisorBody.Everyone)
        {
            int i = Array.IndexOf(RoomWire.Names, b.Who);
            if (i >= 0) s.thinking[i] = b.Thinking;
        }
        return s;
    }

    public static void Put(float[] into, int at, Vector3 p, Quaternion q)
    {
        into[at] = p.x; into[at + 1] = p.y; into[at + 2] = p.z;
        into[at + 3] = q.x; into[at + 4] = q.y; into[at + 5] = q.z; into[at + 6] = q.w;
    }

    public static byte[] Bytes(Color c) { Color32 k = c; return new[] { k.r, k.g, k.b }; }
}
