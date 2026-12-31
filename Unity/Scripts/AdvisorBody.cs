using System.Collections.Generic;
using UnityEngine;

// A human body for an agent. It walks around furniture, looks at you, points at things,
// and moves its mouth when it talks. The Advisor and Crew scripts tell it what to do.
// Character and moves: Microsoft Rocketbox (MIT license).
public class AdvisorBody : MonoBehaviour
{
    public bool Ready { get; private set; }
    public Vector3 Mouth { get { return head != null ? head.position : transform.position + Vector3.up * 1.55f; } }
    public Transform HeadSpot { get { return head; } }
    public bool Walking { get { return path.Count > 0; } }

    // Set by the Advisor.
    public bool talking;
    public float mouthOpen, mouthWide, mouthRound; // CHANGED: real mouth shapes, 0 to 1
    public Vector3? pointAt;
    // CHANGED: also used by the Scout and the Skeptic now
    public Vector3? lookAt;          // looks here instead of at you
    public bool rightHandOnly;
    public float walkSpeed = 0.9f, clipSpeed = 1.22f;
    public Transform RightHand { get { return handR; } }
    public Vector3 Goal { get { return path.Count > 0 ? path[path.Count - 1] : Flat(transform.position); } }
    static readonly List<AdvisorBody> everyone = new List<AdvisorBody>(); // so they don't stand inside each other
    // CHANGED: new. What the phone needs to draw the same person. See PhoneBridge.cs.
    public static List<AdvisorBody> Everyone { get { return everyone; } }
    public string Who { get { return who; } }
    public Transform Model { get { return model; } }
    public Transform[] Bones { get; private set; }
    public SkinnedMeshRenderer Skin { get { return skin; } }
    public string Thinking { get { return Time.time < thoughtUntil ? thought : ""; } }
    string who;
    Color nameColor;
    string thought = "";
    float thoughtUntil;
    public void Think(string words, float seconds = 7f) { thought = words; thoughtUntil = Time.time + seconds; } // CHANGED: what the AI is thinking

    const float Cell = 0.15f, Reach = 4f;  // the walking map: small squares, 4 metres each way

    Animation moves;
    Transform model, head, neck;
    Transform upperL, foreL, handL, upperR, foreR, handR;
    SkinnedMeshRenderer skin;
    int jaw = -1, mouthA = -1, mouthE = -1, mouthO = -1, blinkL = -1, blinkR = -1, smileL = -1, smileR = -1;
    string current = "";
    float gestureUntil, nextBlink, blinkStart = -1f, armLeft, armRight, headTurn;
    int talkClip;

    bool[,] open;
    int size;
    readonly List<Vector3> path = new List<Vector3>();

    // ---------------- building her ----------------

    // parts: the clothes and skin pieces, in the same order as in the character file.
    public bool Build(ClutterScout scout, string name, Color color, params string[] parts)
    {
        who = name;
        nameColor = color;
        var prefab = Resources.Load<GameObject>(who + "/" + who);
        if (prefab == null) return false;

        // An extra parent, so the animations can't undo the size and direction fixes.
        model = new GameObject("Model").transform;
        model.SetParent(transform, false);
        Instantiate(prefab, model);
        skin = model.GetComponentInChildren<SkinnedMeshRenderer>();
        moves = model.GetComponentInChildren<Animation>();
        if (moves == null) moves = model.GetChild(0).gameObject.AddComponent<Animation>();
        moves.playAutomatically = false;
        moves.cullingType = AnimationCullingType.AlwaysAnimate;

        foreach (AnimationClip clip in Resources.LoadAll<AnimationClip>(who + "/" + who))
        {
            string move = clip.name.Substring(clip.name.LastIndexOf('|') + 1);
            if (!clip.legacy || move.StartsWith("__") || moves.GetClip(move) != null) continue;
            moves.AddClip(clip, move);
            moves[move].wrapMode = move == "Yes" || move == "No" ? WrapMode.Once : WrapMode.Loop;
        }
        if (skin == null || moves["Idle"] == null || moves["Walk"] == null)
        {
            Debug.LogWarning("The " + who + "'s body or moves are missing.");
            Destroy(model.gameObject);
            return false;
        }

        head = Bone("Bip01 Head"); neck = Bone("Bip01 Neck");
        upperL = Bone("Bip01 L UpperArm"); foreL = Bone("Bip01 L Forearm"); handL = Bone("Bip01 L Hand");
        upperR = Bone("Bip01 R UpperArm"); foreR = Bone("Bip01 R Forearm"); handR = Bone("Bip01 R Hand");
        jaw = Shape("JawOpen"); mouthA = Shape("Mouth_A");
        mouthE = Shape("Mouth_E"); mouthO = Shape("Mouth_O");
        blinkL = Shape("BlinkL"); blinkR = Shape("BlinkR");
        smileL = Shape("SmileL"); smileR = Shape("SmileR");

        FixSizeAndDirection();
        Dress(parts);
        scout.HideInPictures(skin); // she must never show up in the agents' photos
        foreach (AdvisorBody other in everyone) if (other.open != null) { open = other.open; size = other.size; } // same room, same map
        if (open == null) MakeMap();
        // CHANGED: every bone under the model, in a fixed order
        var bones = new List<Transform>();
        foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) if (t != model) bones.Add(t);
        Bones = bones.ToArray();
        everyone.Add(this);
        Play("Idle");
        Ready = true;
        return true;
    }

    void OnDestroy() { everyone.Remove(this); }

    Transform Bone(string name)
    {
        foreach (Transform t in model.GetComponentsInChildren<Transform>()) if (t.name == name) return t;
        return null;
    }

    int Shape(string ending)
    {
        for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++)
            if (skin.sharedMesh.GetBlendShapeName(i).EndsWith(ending)) return i;
        return -1;
    }

    // Checks her against her own bones, so she's always life-size and faces forward.
    void FixSizeAndDirection()
    {
        Transform foot = Bone("Bip01 L Foot"), toe = Bone("Bip01 L Toe0");
        if (head == null || foot == null || toe == null) return;
        float tall = head.position.y - toe.position.y;
        if (tall > 0.001f && (tall < 1.3f || tall > 1.9f)) model.localScale *= 1.5f / tall;
        Vector3 facing = toe.position - foot.position; facing.y = 0f;
        if (facing.sqrMagnitude > 0.0001f)
        {
            float off = Vector3.SignedAngle(facing, transform.forward, Vector3.up);
            // Feet point outward a little, so only fix big differences.
            if (Mathf.Abs(off) > 45f) model.localRotation = Quaternion.Euler(0f, Mathf.Round(off / 90f) * 90f, 0f);
        }
    }

    void Dress(string[] parts)
    {
        var mats = new Material[skin.sharedMaterials.Length];
        for (int i = 0; i < mats.Length; i++)
        {
            string part = who + "/" + who + "_" + parts[Mathf.Min(i, parts.Length - 1)];
            mats[i] = part.EndsWith("_hair") ? Cloth(part, null, true) : Cloth(part + "_color", part + "_normal", false);
        }
        skin.sharedMaterials = mats;
        skin.updateWhenOffscreen = true;
    }

    static Material Cloth(string color, string bumps, bool seeThrough)
    {
        var m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        m.SetTexture("_BaseMap", Resources.Load<Texture2D>(color));
        m.SetFloat("_Smoothness", 0.15f);
        if (bumps != null)
        {
            m.SetTexture("_BumpMap", Resources.Load<Texture2D>(bumps));
            m.EnableKeyword("_NORMALMAP");
        }
        if (seeThrough) // strands of hair and eyelashes
        {
            m.SetFloat("_AlphaClip", 1f);
            m.SetFloat("_Cutoff", 0.4f);
            m.SetFloat("_Cull", 0f);
            m.EnableKeyword("_ALPHATEST_ON");
            m.renderQueue = 2450;
        }
        return m;
    }

    // ---------------- finding her way ----------------

    // Marks every small square of floor where a person fits.
    void MakeMap()
    {
        size = Mathf.RoundToInt(Reach * 2f / Cell) + 1;
        open = new bool[size, size];
        for (int x = 0; x < size; x++)
            for (int z = 0; z < size; z++)
            {
                Vector3 p = Spot(x, z);
                if (!Physics.Raycast(p + Vector3.up * 1.6f, Vector3.down, out RaycastHit floor, 1.9f)) continue;
                if (Mathf.Abs(floor.point.y) > 0.12f) continue;
                if (Physics.CheckCapsule(p + Vector3.up * 0.5f, p + Vector3.up * 1.45f, 0.18f)) continue;
                open[x, z] = true;
            }
        KeepBiggestArea();
    }

    // Drops small gaps she could never walk to, like the space behind a desk.
    void KeepBiggestArea()
    {
        var area = new int[size, size];
        int areas = 0, biggest = 0, most = 0;
        for (int i = 0; i < size * size; i++)
        {
            if (!open[i / size, i % size] || area[i / size, i % size] != 0) continue;
            areas++;
            int count = 0;
            var todo = new Stack<int>();
            todo.Push(i);
            area[i / size, i % size] = areas;
            while (todo.Count > 0)
            {
                int at = todo.Pop(), x = at / size, z = at % size;
                count++;
                for (int side = 0; side < 4; side++)
                {
                    int nx = x + (side == 0 ? 1 : side == 1 ? -1 : 0), nz = z + (side == 2 ? 1 : side == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= size || nz >= size || !open[nx, nz] || area[nx, nz] != 0) continue;
                    area[nx, nz] = areas;
                    todo.Push(nx * size + nz);
                }
            }
            if (count > most) { most = count; biggest = areas; }
        }
        for (int i = 0; i < size * size; i++)
            if (area[i / size, i % size] != biggest) open[i / size, i % size] = false;
        Debug.Log("Advisor: " + most + " floor squares she can stand on.");
    }

    Vector3 Spot(int x, int z) { return new Vector3(x * Cell - Reach, 0f, z * Cell - Reach); }
    int Index(float v) { return Mathf.Clamp(Mathf.RoundToInt((v + Reach) / Cell), 0, size - 1); }

    // Picks a good place to stand: near the thing, but not in your way or in your face.
    public bool FindPlace(Vector3 you, Vector3 forward, Vector3? thing, out Vector3 best)
    {
        best = transform.position;
        float bestScore = float.PositiveInfinity;
        forward.y = 0f; forward.Normalize();
        for (int x = 0; x < size; x++)
            for (int z = 0; z < size; z++)
            {
                if (!open[x, z]) continue;
                Vector3 p = Spot(x, z);
                Vector3 toP = p - you; toP.y = 0f;
                float far = toP.magnitude;
                float score = far < 0.9f ? (0.9f - far) * 12f : 0f;
                score += Crowd(p) * 14f; // CHANGED: leaves room for the others
                if (thing.HasValue)
                {
                    Vector3 t = thing.Value; t.y = 0f;
                    Vector3 toThing = t - you; toThing.y = 0f;
                    float gap = Vector3.Distance(p, t);
                    score += Mathf.Abs(gap - 0.7f) * 2f;
                    float between = Vector3.Angle(toP, toThing);
                    if (between < 22f && far < toThing.magnitude + 0.2f) score += (22f - between) * 0.2f; // would block the view
                    if (between > 55f) score += (between - 55f) * 0.03f;
                }
                else
                {
                    score += Mathf.Abs(far - 1.4f) * 1.5f;
                    score += Mathf.Abs(Vector3.Angle(toP, forward) - 30f) * 0.04f; // a bit to the side
                }
                score += Vector3.Distance(p, Flat(transform.position)) * 0.25f; // don't walk far for no reason
                if (score < bestScore) { bestScore = score; best = p; }
            }
        return bestScore < float.PositiveInfinity;
    }

    // CHANGED: new. How much someone standing here would bump into the others. 0 is free.
    float Crowd(Vector3 p)
    {
        float most = 0f;
        foreach (AdvisorBody other in everyone)
            if (other != this) most = Mathf.Max(most, 0.7f - Vector3.Distance(p, other.Goal));
        return Mathf.Max(0f, most);
    }

    // CHANGED: new. The closest free place to a spot.
    public Vector3 FreeNear(Vector3 spot, Vector3 you)
    {
        spot.y = you.y = 0f;
        Vector3 best = Flat(transform.position);
        float bestScore = float.PositiveInfinity;
        for (int x = 0; x < size; x++)
            for (int z = 0; z < size; z++)
            {
                if (!open[x, z]) continue;
                Vector3 p = Spot(x, z);
                float score = Vector3.Distance(p, spot) + Crowd(p) * 6f + Mathf.Max(0f, 0.7f - Vector3.Distance(p, you)) * 6f;
                if (score < bestScore) { bestScore = score; best = p; }
            }
        return best;
    }

    // CHANGED: new. Somewhere to wait that doesn't hide anything you need to see.
    public Vector3 QuietPlace(Vector3 you, List<Vector3> things)
    {
        you.y = 0f;
        Vector3 best = Flat(transform.position);
        float bestScore = float.PositiveInfinity;
        for (int x = 0; x < size; x++)
            for (int z = 0; z < size; z++)
            {
                if (!open[x, z]) continue;
                Vector3 p = Spot(x, z);
                float score = Crowd(p) * 14f + Mathf.Max(0f, 1.3f - Vector3.Distance(p, you)) * 8f + InTheWay(p, you, things)
                            + Vector3.Distance(p, Flat(transform.position)) * 0.15f;
                if (score < bestScore) { bestScore = score; best = p; }
            }
        return best;
    }

    public static float InTheWay(Vector3 p, Vector3 you, List<Vector3> things)
    {
        float sum = 0f;
        foreach (Vector3 thing in things)
        {
            Vector3 toThing = Flat(thing - you), toP = Flat(p - you);
            float angle = Vector3.Angle(toP, toThing);
            // CHANGED: someone close by fills your view, even a bit off to the side
            if (angle < 50f && toP.magnitude < 1.9f) sum += (1.9f - toP.magnitude) * (50f - angle) * 0.05f / things.Count;
            if (toP.magnitude > toThing.magnitude + 0.2f) continue; // behind it
            if (angle < 20f) sum += (20f - angle) * 0.1f;
        }
        return sum;
    }

    // CHANGED: new. Keeps her from pacing back and forth over tiny differences.
    public bool WorthWalking(Vector3 spot, Vector3 you)
    {
        return Vector3.Distance(spot, Flat(transform.position)) > 0.6f
            || Vector3.Distance(Flat(you), Flat(transform.position)) < 0.6f;
    }

    public void Teleport(Vector3 spot) { path.Clear(); transform.position = spot; }

    // Finds a way around the furniture.
    public void WalkTo(Vector3 goal)
    {
        path.Clear();
        int sx = Index(transform.position.x), sz = Index(transform.position.z);
        int gx = Index(goal.x), gz = Index(goal.z);
        if (sx == gx && sz == gz) return;

        var cost = new float[size, size];
        var from = new int[size, size];
        var done = new bool[size, size];
        for (int x = 0; x < size; x++) for (int z = 0; z < size; z++) cost[x, z] = float.PositiveInfinity;
        cost[sx, sz] = 0f;
        var border = new List<int> { sx * size + sz };
        while (border.Count > 0)
        {
            int pick = 0;
            for (int i = 1; i < border.Count; i++)
                if (cost[border[i] / size, border[i] % size] < cost[border[pick] / size, border[pick] % size]) pick = i;
            int here = border[pick];
            border.RemoveAt(pick);
            int cx = here / size, cz = here % size;
            if (done[cx, cz]) continue;
            done[cx, cz] = true;
            if (cx == gx && cz == gz) break;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    int nx = cx + dx, nz = cz + dz;
                    if ((dx == 0 && dz == 0) || nx < 0 || nz < 0 || nx >= size || nz >= size) continue;
                    if (!open[nx, nz] || done[nx, nz]) continue;
                    if (dx != 0 && dz != 0 && (!open[cx, nz] || !open[nx, cz])) continue; // don't cut corners
                    float c = cost[cx, cz] + (dx != 0 && dz != 0 ? 1.414f : 1f);
                    if (InSomeone(Spot(nx, nz))) c += 8f; // goes around people, not through them
                    if (c >= cost[nx, nz]) continue;
                    cost[nx, nz] = c;
                    from[nx, nz] = here;
                    border.Add(nx * size + nz);
                }
        }
        if (!done[gx, gz]) return; // no way through, so stay put

        var steps = new List<Vector3>();
        for (int at = gx * size + gz; at != sx * size + sz; at = from[at / size, at % size]) steps.Add(Spot(at / size, at % size));
        steps.Reverse();
        // Skip steps she can walk straight past, so she doesn't zigzag.
        Vector3 last = Flat(transform.position);
        for (int i = 0; i < steps.Count;)
        {
            int next = i;
            for (int j = steps.Count - 1; j > i; j--) if (Clear(last, steps[j])) { next = j; break; }
            path.Add(steps[next]);
            last = steps[next];
            i = next + 1;
        }
    }

    bool InSomeone(Vector3 p)
    {
        if (Vector3.Distance(p, Flat(Camera.main.transform.position)) < 0.5f) return true;
        foreach (AdvisorBody other in everyone)
            if (other != this && !other.Walking && Vector3.Distance(p, Flat(other.transform.position)) < 0.4f) return true;
        return false;
    }

    bool Clear(Vector3 a, Vector3 b)
    {
        int n = Mathf.CeilToInt(Vector3.Distance(a, b) / (Cell * 0.5f));
        for (int i = 1; i <= n; i++)
        {
            Vector3 p = Vector3.Lerp(a, b, i / (float)n);
            if (!open[Index(p.x), Index(p.z)] || InSomeone(p)) return false;
        }
        return true;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    // ---------------- moving ----------------

    public void Gesture(string name)
    {
        if (!Ready || Walking || moves[name] == null) return;
        moves[name].time = 0f;
        moves.CrossFade(name, 0.2f);
        current = name;
        gestureUntil = Time.time + Mathf.Min(moves[name].length - 0.2f, 2f);
    }

    void Play(string name)
    {
        if (current == name || moves[name] == null) return;
        current = name;
        moves.CrossFade(name, 0.3f);
    }

    void Update()
    {
        if (!Ready) return;
        Vector3 you = Flat(Camera.main.transform.position);
        Vector3 face = you - Flat(transform.position);

        if (path.Count > 0)
        {
            Vector3 to = path[0] - Flat(transform.position);
            face = to;
            float step = walkSpeed * Time.deltaTime;
            // Turns toward the next point first, then walks.
            float ahead = Mathf.Clamp01(1.3f - Vector3.Angle(transform.forward, to) / 60f);
            if (to.magnitude <= step + 0.02f) { transform.position = path[0]; path.RemoveAt(0); }
            else transform.position += to.normalized * step * ahead;
            moves["Walk"].speed = walkSpeed / clipSpeed;
            Play("Walk");
        }
        else
        {
            if (lookAt.HasValue) face = Flat(lookAt.Value) - Flat(transform.position);
            else if (pointAt.HasValue)
            {
                // Turns her body partway toward the thing, so the point looks natural.
                Vector3 thing = Flat(pointAt.Value) - Flat(transform.position);
                float turn = Mathf.Clamp(Vector3.SignedAngle(face, thing, Vector3.up), -80f, 80f) * 0.45f;
                face = Quaternion.Euler(0f, turn, 0f) * face;
            }
            if (Time.time > gestureUntil)
            {
                if (talking && !pointAt.HasValue)
                {
                    if (!current.StartsWith("Talk")) { talkClip = 3 - Mathf.Max(talkClip, 1); Play("Talk" + talkClip); }
                }
                else Play("Idle");
            }
        }
        if (face.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(face), 1f - Mathf.Exp(-5f * Time.deltaTime));
    }

    // Runs after the animation, so these go on top of it.
    void LateUpdate()
    {
        if (!Ready) return;
        float dt = Time.deltaTime;

        // Head follows your eyes, unless you're behind her.
        Vector3 toYou = (lookAt ?? Camera.main.transform.position) - head.position;
        bool canLook = Vector3.Angle(transform.forward, Flat(toYou)) < 75f;
        headTurn = Mathf.MoveTowards(headTurn, canLook ? 0.75f : 0f, dt * 2f);
        Quaternion look = Quaternion.FromToRotation(transform.forward, toYou.normalized);
        if (neck != null) neck.rotation = Quaternion.Slerp(Quaternion.identity, look, headTurn * 0.4f) * neck.rotation;
        head.rotation = Quaternion.Slerp(Quaternion.identity, look, headTurn * 0.6f) * head.rotation;

        // Points with the closer arm.
        bool point = pointAt.HasValue && !Walking;
        bool left = point && !rightHandOnly && Vector3.Dot(transform.right, pointAt.Value - transform.position) < 0f;
        armLeft = Mathf.MoveTowards(armLeft, point && left ? 1f : 0f, dt * 2.5f);
        armRight = Mathf.MoveTowards(armRight, point && !left ? 1f : 0f, dt * 2.5f);
        if (pointAt.HasValue) lastPoint = pointAt.Value;
        Arm(upperL, foreL, handL, Smooth(armLeft));
        Arm(upperR, foreR, handR, Smooth(armRight));

        // Mouth, blinking and a light smile.
        // CHANGED: the lips now follow each sound, not just how loud she is
        Set(jaw, mouthOpen * 22f);
        Set(mouthA, mouthOpen * 30f);
        Set(mouthE, mouthWide * 50f);
        Set(mouthO, mouthRound * 75f);
        float smile = 22f * (1f - 0.7f * mouthRound);
        Set(smileL, smile); Set(smileR, smile);
        if (Time.time > nextBlink) { blinkStart = Time.time; nextBlink = Time.time + Random.Range(2.5f, 5.5f); }
        float b = (Time.time - blinkStart) / 0.16f;
        float shut = b >= 0f && b <= 1f ? Mathf.Sin(b * Mathf.PI) * 100f : 0f;
        Set(blinkL, shut); Set(blinkR, shut);
    }

    Vector3 lastPoint;

    void Arm(Transform upper, Transform fore, Transform hand, float amount)
    {
        if (amount <= 0f || upper == null || fore == null || hand == null) return;
        Vector3 to = (lastPoint - upper.position).normalized;
        upper.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(fore.position - upper.position, to), amount) * upper.rotation;
        fore.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(hand.position - fore.position, to), amount * 0.9f) * fore.rotation;
    }

    // CHANGED: new. A name above each head, so everyone knows who does what.
    void OnGUI()
    {
        if (!Ready) return;
        Vector3 p = Camera.main.WorldToScreenPoint(head.position + Vector3.up * 0.32f);
        if (p.z < 0.3f) return;
        var style = new GUIStyle(GUI.skin.label) { fontSize = 18, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        GUI.color = nameColor;
        GUI.Label(new Rect(p.x - 80f, Screen.height - p.y - 14f, 160f, 28f), who, style);
        GUI.color = Color.white;
        // CHANGED: only when the head is really on screen, so it doesn't cover the text in the corner
        if (Time.time < thoughtUntil && thought.Length > 0 && p.x > 0f && p.x < Screen.width)
        {
            var words = new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            float tall = words.CalcHeight(new GUIContent(thought), 230f) + 10f;
            float left = Mathf.Clamp(p.x - 125f, 5f, Screen.width - 255f);
            float top = Mathf.Clamp(Screen.height - p.y - 16f - tall, 40f, Screen.height - tall);
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.DrawTexture(new Rect(left, top, 250f, tall), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(left + 10f, top, 230f, tall), thought, words);
        }
    }

    static float Smooth(float t) { return t * t * (3f - 2f * t); }

    void Set(int shape, float value) { if (shape >= 0) skin.SetBlendShapeWeight(shape, value); }
}
