using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;
using UnityEngine.InputSystem;

// AirPods head tracking + Xbox left-stick walking, on one camera.
// - Head rotation arrives from the HeadTracker Mac app over UDP 127.0.0.1:9000 as "x,y,z,w".
// - Left stick (or WASD) walks in the direction you are looking, staying level.
// - Y on the pad (or R on the keyboard) recenters: "where I'm facing now = straight ahead".
// - With no AirPods data, arrow keys look around so you can still test.
// Attach this to the Main Camera.
public class PlayerMove : MonoBehaviour
{
    [Header("Movement")]
    public float moveSpeed = 2.5f;      // metres per second (slow walking pace feels best)
    public float stickDeadzone = 0.15f; // ignore tiny stick drift
    public float eyeHeight = 1.6f;

    // CHANGED: new settings so you can't walk through walls or furniture
    [Header("Walls")]
    public bool blockWalls = true;
    public float bodyRadius = 0.2f;     // how close you can get to things, in metres

    [Header("AirPods head tracking")]
    public int port = 9000;
    public float smoothing = 20f;       // higher = snappier, lower = smoother
    // Flip any of these if that direction moves the wrong way.
    public bool invertYaw = true;       // turning left/right
    public bool invertPitch = true;     // nodding up/down
    public bool invertRoll = false;     // tilting ear to shoulder

    // CHANGED: new. Predicts your head turn instead of smoothing it, which gets rid of most of the lag.
    // Press P while playing to switch between this and the old feel.
    [Header("Smooth head (P switches it)")]
    public bool smoothHead = true;
    public float guessAhead = 0.015f;   // seconds, for the Mac's own screen

    [Header("Test scene")]
    public bool buildTestScene = true;  // spawns a floor and some boxes so you can see movement

    // CHANGED: new. The phone app moves you when it's connected. See PhoneBridge.cs.
    float drivenUntil = -1f;
    Vector3 drivenPlace;
    Quaternion drivenTurn = Quaternion.identity;
    public void Drive(Vector3 place, Quaternion turn, float headYaw, float headPitch)
    {
        if (Time.unscaledTime > drivenUntil) transform.SetPositionAndRotation(place, turn); // just joined
        drivenPlace = place; drivenTurn = turn;
        yaw = headYaw; pitch = headPitch;
        HeadLive = true;
        drivenUntil = Time.unscaledTime + 1f;
    }

    // Shared with the network thread.
    private readonly object lockObj = new object();
    private Quaternion latestApple = Quaternion.identity;
    private int packetsReceived = 0;
    private DateTime lastPacketTime = DateTime.MinValue;

    private UdpClient udp;
    private Thread listenThread;
    private volatile bool running;

    private volatile float yawOffset = 0f; // set by recenter. CHANGED: the network thread reads it too now
    // CHANGED: new. Works out how your head is turning, for the smooth mode and the phone.
    private readonly HeadPredictor predictor = new HeadPredictor();
    private static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    public event Action NewHeadAngle;   // CHANGED: new. Called from the network thread for every AirPods angle
    private bool needsFirstRecenter = true;
    private float yaw, pitch, roll;     // Unity-space angles, for display

    // CHANGED: lets other scripts read the head angles (used for nodding and shaking)
    public bool HeadLive { get; private set; }
    public float HeadYaw { get { return yaw; } }
    public float HeadPitch { get { return pitch; } }
    private float keyYaw, keyPitch;     // arrow-key look when AirPods are off

    void Start()
    {
        Application.runInBackground = true; // keep receiving while another app has focus
        transform.position = new Vector3(0f, eyeHeight, 0f);
        if (buildTestScene) BuildTestScene();
        StartListening();
    }

    // ---------------- network ----------------

    void StartListening()
    {
        try
        {
            udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
            running = true;
            listenThread = new Thread(ListenLoop) { IsBackground = true };
            listenThread.Start();
        }
        catch (Exception e)
        {
            Debug.LogError("Could not open UDP port " + port + ": " + e.Message);
        }
    }

    void ListenLoop()
    {
        var from = new IPEndPoint(IPAddress.Any, 0);
        while (running)
        {
            try
            {
                byte[] data = udp.Receive(ref from);
                string[] p = System.Text.Encoding.UTF8.GetString(data).Split(',');
                if (p.Length < 4) continue;
                var q = new Quaternion(
                    float.Parse(p[0], CultureInfo.InvariantCulture),
                    float.Parse(p[1], CultureInfo.InvariantCulture),
                    float.Parse(p[2], CultureInfo.InvariantCulture),
                    float.Parse(p[3], CultureInfo.InvariantCulture));
                lock (lockObj)
                {
                    latestApple = q;
                    packetsReceived++;
                    lastPacketTime = DateTime.UtcNow;
                }
                // CHANGED: new. Also feeds the predictor, using the same angles as before.
                // If anything in here ever fails, the normal tracking above keeps going.
                try
                {
                    AppleEuler(q, out float aYaw, out float aPitch, out float aRoll);
                    predictor.Add(HeadPredictor.FromAngles(invertPitch ? -aPitch : aPitch, invertYaw ? -aYaw : aYaw,
                                                           invertRoll ? -aRoll : aRoll), clock.Elapsed.TotalSeconds);
                    NewHeadAngle?.Invoke();
                }
                catch (Exception e) { Debug.LogWarning("Smooth head: " + e.Message); }
            }
            catch (SocketException) { /* socket closed when Play stops */ }
            catch (ObjectDisposedException) { break; }
            catch (FormatException) { /* skip a bad packet */ }
        }
    }

    void OnDisable() { StopListening(); }
    void OnApplicationQuit() { StopListening(); }

    void StopListening()
    {
        running = false;
        try { udp?.Close(); } catch { }
        udp = null;
    }

    // ---------------- every frame ----------------

    void Update()
    {
        // CHANGED: new. The phone is in charge, so the AirPods and the stick don't move you here.
        if (Time.unscaledTime < drivenUntil)
        {
            float ease = 1f - Mathf.Exp(-30f * Time.unscaledDeltaTime);
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, drivenPlace, ease), Quaternion.Slerp(transform.rotation, drivenTurn, ease));
            return;
        }
        var pad = Gamepad.current;
        var keys = Keyboard.current;

        Quaternion appleQ;
        bool airpodsLive;
        lock (lockObj)
        {
            appleQ = latestApple;
            airpodsLive = (DateTime.UtcNow - lastPacketTime).TotalSeconds < 0.5;
        }

        // --- head look ---
        Quaternion target;
        HeadLive = airpodsLive; // CHANGED: shared with the nod detector
        if (airpodsLive)
        {
            AppleEuler(appleQ, out float aYaw, out float aPitch, out float aRoll);
            float y = invertYaw ? -aYaw : aYaw;
            float p = invertPitch ? -aPitch : aPitch;
            float r = invertRoll ? -aRoll : aRoll;

            bool recenter = (pad != null && pad.buttonNorth.wasPressedThisFrame)
                         || (keys != null && keys.rKey.wasPressedThisFrame);
            if (needsFirstRecenter || recenter)
            {
                yawOffset = y;
                needsFirstRecenter = false;
            }

            yaw = y - yawOffset; pitch = p; roll = r;
            target = Quaternion.Euler(pitch, yaw, roll);
        }
        else
        {
            // Fallback: arrow keys look around.
            if (keys != null)
            {
                if (keys.leftArrowKey.isPressed)  keyYaw   -= 90f * Time.deltaTime;
                if (keys.rightArrowKey.isPressed) keyYaw   += 90f * Time.deltaTime;
                if (keys.upArrowKey.isPressed)    keyPitch -= 60f * Time.deltaTime;
                if (keys.downArrowKey.isPressed)  keyPitch += 60f * Time.deltaTime;
            }
            keyPitch = Mathf.Clamp(keyPitch, -80f, 80f);
            yaw = keyYaw; pitch = keyPitch; roll = 0f;
            target = Quaternion.Euler(pitch, yaw, 0f);
            needsFirstRecenter = true; // recenter again when AirPods come back
        }

        // CHANGED: P switches between the new smooth head and the old way. The old way is exactly as it was.
        if (keys != null && keys.pKey.wasPressedThisFrame)
        {
            smoothHead = !smoothHead;
            Debug.Log("Smooth head is " + (smoothHead ? "ON (new)" : "OFF (old way)") + ".");
        }
        if (airpodsLive && smoothHead && HeadNow(out double[] turn, out double[] spin, out double age))
        {
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            double[] aim = HeadPredictor.Carry(turn, spin, Math.Min(HeadPredictor.LongestGuess, age + guessAhead));
            // Keep turning at the head's own speed, then ease out the small leftover error.
            double[] moved = HeadPredictor.Carry(FromUnity(transform.rotation), spin, dt);
            transform.rotation = Quaternion.Slerp(ToUnity(moved), ToUnity(aim), 1f - Mathf.Exp(-55f * dt));
        }
        else
            transform.rotation = Quaternion.Slerp(transform.rotation, target,
                                                  1f - Mathf.Exp(-smoothing * Time.deltaTime));

        // --- walk with the left stick, in the direction the head faces ---
        Vector2 move = pad != null ? pad.leftStick.ReadValue() : Vector2.zero;
        if (keys != null)
        {
            if (keys.wKey.isPressed) move.y += 1f;
            if (keys.sKey.isPressed) move.y -= 1f;
            if (keys.dKey.isPressed) move.x += 1f;
            if (keys.aKey.isPressed) move.x -= 1f;
        }
        if (move.magnitude < stickDeadzone) move = Vector2.zero;
        move = Vector2.ClampMagnitude(move, 1f);

        Quaternion headingOnly = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        Vector3 step = headingOnly * new Vector3(move.x, 0f, move.y) * moveSpeed * Time.deltaTime;
        // CHANGED: stop or slide when something solid is in the way
        if (blockWalls) step = StopAtWalls(step);
        Vector3 pos = transform.position + step;
        pos.y = eyeHeight;
        transform.position = pos;
    }

    // CHANGED: rewritten. The old version could leak through furniture once you touched it.
    // This one checks the new spot itself, and only moves there if nothing solid is in it.
    Vector3 StopAtWalls(Vector3 step)
    {
        if (step.sqrMagnitude < 1e-10f) return Vector3.zero;
        step = Vector3.ClampMagnitude(step, 0.1f); // a slow frame can't jump you through a wall

        // If we somehow start inside something, let the player walk out.
        if (Touching(transform.position)) return step;

        // Try straight ahead first, then slide a bit more to each side.
        for (int angle = 0; angle <= 80; angle += 20)
        {
            float slow = Mathf.Cos(angle * Mathf.Deg2Rad);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 tryStep = Quaternion.Euler(0f, angle * side, 0f) * step * slow;
                Vector3 spot = transform.position + tryStep;
                bool floorBelow = Physics.Raycast(spot, Vector3.down, eyeHeight + 0.5f);
                if (floorBelow && !Touching(spot)) return tryStep;
            }
        }
        return Vector3.zero;
    }

    // CHANGED: new helper. True if a person standing at this spot would touch something solid.
    bool Touching(Vector3 eye)
    {
        Vector3 feet = eye - Vector3.up * eyeHeight;
        // The body starts above ankle height, so small things on the floor don't block you.
        Vector3 low = feet + Vector3.up * (0.35f + bodyRadius);
        Vector3 high = feet + Vector3.up * (eyeHeight - bodyRadius);
        return Physics.CheckCapsule(low, high, bodyRadius);
    }

    // CHANGED: new. The newest head turn after recentering, how fast it's turning, and how old it is in seconds.
    // Safe to call from any thread.
    public bool HeadNow(out double[] turn, out double[] spin, out double age)
    {
        bool ok = predictor.Newest(clock.Elapsed.TotalSeconds, out turn, out spin, out age) && age < 0.5;
        double[] center = HeadPredictor.FromAngles(0, -yawOffset, 0);
        turn = HeadPredictor.Multiply(center, turn);
        double a = -yawOffset * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
        spin = new[] { c * spin[0] + s * spin[2], spin[1], c * spin[2] - s * spin[0] };
        return ok;
    }

    public static Quaternion ToUnity(double[] q) { return new Quaternion((float)q[0], (float)q[1], (float)q[2], (float)q[3]); }
    public static double[] FromUnity(Quaternion q) { return new double[] { q.x, q.y, q.z, q.w }; }

    // Apple's attitude Euler angles from its quaternion (degrees).
    // Apple builds rotation as yaw (Z) * pitch (X) * roll (Y).
    static void AppleEuler(Quaternion q, out float yawDeg, out float pitchDeg, out float rollDeg)
    {
        float x = q.x, y = q.y, z = q.z, w = q.w;
        float sinP = Mathf.Clamp(2f * (w * x + y * z), -1f, 1f);
        pitchDeg = Mathf.Asin(sinP) * Mathf.Rad2Deg;
        rollDeg  = Mathf.Atan2(2f * (w * y - x * z), 1f - 2f * (x * x + y * y)) * Mathf.Rad2Deg;
        yawDeg   = Mathf.Atan2(2f * (w * z - x * y), 1f - 2f * (x * x + z * z)) * Mathf.Rad2Deg;
    }

    // ---------------- on-screen status ----------------

    void OnGUI()
    {
        int live;
        bool airpodsLive;
        lock (lockObj)
        {
            live = packetsReceived;
            airpodsLive = (DateTime.UtcNow - lastPacketTime).TotalSeconds < 0.5;
        }
        if (Time.unscaledTime < drivenUntil) // CHANGED: new
        {
            GUI.Label(new Rect(10, Screen.height - 34, 500, 30), "Your phone is in the room. This is what you see.");
            return;
        }
        GUI.skin.label.fontSize = 20;
        GUILayout.BeginArea(new Rect(10, Screen.height - 150, Screen.width - 20, 150));
        GUILayout.Label("AirPods: " + (airpodsLive ? "LIVE" : "no data (arrow keys look)") +
                        "   packets: " + live);
        GUILayout.Label(string.Format("yaw {0,6:0}   pitch {1,6:0}   roll {2,6:0}", yaw, pitch, roll));
        GUILayout.Label("Gamepad: " + (Gamepad.current != null ? Gamepad.current.displayName : "none (WASD)"));
        GUILayout.Label("Left stick / WASD = walk    Y / R = recenter    P = smooth head " + (smoothHead ? "ON" : "OFF"));
        GUILayout.EndArea();
    }

    // Builds a floor and a few boxes at runtime so there is something to walk around.
    void BuildTestScene()
    {
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "Floor";
        floor.transform.localScale = new Vector3(5f, 1f, 5f);

        for (int i = 0; i < 8; i++)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = "Box " + (i + 1);
            float a = i * Mathf.PI * 2f / 8f;
            box.transform.position = new Vector3(Mathf.Cos(a) * 6f, 0.5f, Mathf.Sin(a) * 6f);
        }

        // One tall red box straight ahead, so "forward" is obvious.
        var front = GameObject.CreatePrimitive(PrimitiveType.Cube);
        front.name = "Front marker";
        front.transform.position = new Vector3(0f, 1.5f, 4f);
        front.transform.localScale = new Vector3(1f, 3f, 1f);
        front.GetComponent<Renderer>().material.color = Color.red;
    }
}
